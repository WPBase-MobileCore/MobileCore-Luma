using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using LumiaLightroom.Models;

namespace LumiaLightroom.Services
{
    /// <summary>严格的 luma.preset v1 JSON 编解码器；仅使用 WP8.1/UWP 共有的 BCL。</summary>
    public static class PresetCodec
    {
        public const int MaxJsonBytes = 256 * 1024;
        public const int MaxNameLength = 80;
        public const int MaxDescriptionLength = 500;
        public const int MaxStringLength = 4096;
        private const int MaxDepth = 16;
        private const int MaxArrayItems = 64;

        private sealed class JsonNumber
        {
            public string Text;
            public double Value;
        }

        private sealed class JsonObject
        {
            public readonly Dictionary<string, object> Fields =
                new Dictionary<string, object>(StringComparer.Ordinal);
        }

        private sealed class AdjustmentField
        {
            public readonly string Name;
            public readonly double Min;
            public readonly double Max;
            public readonly bool Integer;
            public readonly Func<PresetAdjustmentSettings, double> Get;
            public readonly Action<PresetAdjustmentSettings, double> Set;

            public AdjustmentField(string name, double min, double max, bool integer,
                Func<PresetAdjustmentSettings, double> get, Action<PresetAdjustmentSettings, double> set)
            {
                Name = name;
                Min = min;
                Max = max;
                Integer = integer;
                Get = get;
                Set = set;
            }
        }

        // 顺序即序列化顺序；新增 AdjustmentSettings 标量时必须同步更新此表与 JSON Schema。
        private static readonly AdjustmentField[] AdjustmentFields =
        {
            new AdjustmentField("exposure", -100, 100, false, a => a.Exposure, (a, v) => a.Exposure = v),
            new AdjustmentField("contrast", -100, 100, false, a => a.Contrast, (a, v) => a.Contrast = v),
            new AdjustmentField("highlights", -100, 100, false, a => a.Highlights, (a, v) => a.Highlights = v),
            new AdjustmentField("shadows", -100, 100, false, a => a.Shadows, (a, v) => a.Shadows = v),
            new AdjustmentField("whites", -100, 100, false, a => a.Whites, (a, v) => a.Whites = v),
            new AdjustmentField("blacks", -100, 100, false, a => a.Blacks, (a, v) => a.Blacks = v),
            new AdjustmentField("temperature", -100, 100, false, a => a.Temperature, (a, v) => a.Temperature = v),
            new AdjustmentField("tint", -100, 100, false, a => a.Tint, (a, v) => a.Tint = v),
            new AdjustmentField("saturation", -100, 100, false, a => a.Saturation, (a, v) => a.Saturation = v),
            new AdjustmentField("vibrance", -100, 100, false, a => a.Vibrance, (a, v) => a.Vibrance = v),
            new AdjustmentField("hue", -100, 100, false, a => a.Hue, (a, v) => a.Hue = v),
            new AdjustmentField("splitHighlights", -100, 100, false, a => a.SplitHighlights, (a, v) => a.SplitHighlights = v),
            new AdjustmentField("splitShadows", -100, 100, false, a => a.SplitShadows, (a, v) => a.SplitShadows = v),
            new AdjustmentField("clarity", -100, 100, false, a => a.Clarity, (a, v) => a.Clarity = v),
            new AdjustmentField("sharpness", -100, 100, false, a => a.Sharpness, (a, v) => a.Sharpness = v),
            new AdjustmentField("grain", 0, 100, false, a => a.Grain, (a, v) => a.Grain = v),
            new AdjustmentField("fade", 0, 100, false, a => a.Fade, (a, v) => a.Fade = v),
            new AdjustmentField("rotationSteps", 0, 3, true, a => a.RotationSteps, (a, v) => a.RotationSteps = (int)v),
            new AdjustmentField("cropLeft", 0, 0.9, false, a => a.CropLeft, (a, v) => a.CropLeft = v),
            new AdjustmentField("cropTop", 0, 0.9, false, a => a.CropTop, (a, v) => a.CropTop = v),
            new AdjustmentField("cropRight", 0, 0.9, false, a => a.CropRight, (a, v) => a.CropRight = v),
            new AdjustmentField("cropBottom", 0, 0.9, false, a => a.CropBottom, (a, v) => a.CropBottom = v),
            new AdjustmentField("blurMode", 0, 3, true, a => a.BlurMode, (a, v) => a.BlurMode = (int)v),
            new AdjustmentField("blurStrength", 0, 100, false, a => a.BlurStrength, (a, v) => a.BlurStrength = v),
            new AdjustmentField("focusRadius", 5, 90, false, a => a.FocusRadius, (a, v) => a.FocusRadius = v),
            new AdjustmentField("focusX", 0, 1, false, a => a.FocusX, (a, v) => a.FocusX = v),
            new AdjustmentField("focusY", 0, 1, false, a => a.FocusY, (a, v) => a.FocusY = v),
            new AdjustmentField("mosaic", 0, 100, false, a => a.Mosaic, (a, v) => a.Mosaic = v),
            new AdjustmentField("vignette", 0, 100, false, a => a.Vignette, (a, v) => a.Vignette = v),
        };

        public static string Serialize(PresetDocument document)
        {
            Validate(document);
            var output = new StringBuilder(4096);
            output.Append("{\"schemaVersion\":1,\"kind\":\"luma.preset\",\"id\":");
            AppendString(output, document.Id);
            output.Append(",\"name\":");
            AppendString(output, document.Name);
            output.Append(",\"description\":");
            AppendString(output, document.Description ?? string.Empty);
            output.Append(",\"favorite\":").Append(document.Favorite ? "true" : "false");
            output.Append(",\"adjustments\":{");
            for (int i = 0; i < AdjustmentFields.Length; i++)
            {
                if (i != 0) output.Append(',');
                AdjustmentField field = AdjustmentFields[i];
                output.Append('"').Append(field.Name).Append("\":");
                AppendNumber(output, field.Get(document.Adjustments));
            }
            output.Append("},\"curves\":{");
            AppendCurve(output, "master", document.Curves.Master);
            output.Append(',');
            AppendCurve(output, "red", document.Curves.Red);
            output.Append(',');
            AppendCurve(output, "green", document.Curves.Green);
            output.Append(',');
            AppendCurve(output, "blue", document.Curves.Blue);
            output.Append("}}");
            string json = output.ToString();
            if (Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
                throw new PresetFormatException("document", "预设 JSON 超过 256 KiB。");
            return json;
        }

        public static PresetDocument Deserialize(string json)
        {
            if (json == null) throw new PresetFormatException("document", "预设 JSON 不能为 null。");
            if (Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
                throw new PresetFormatException("document", "预设 JSON 超过 256 KiB。");

            JsonObject root;
            try
            {
                int position = 0;
                root = ReadObject(json, ref position, 0);
                SkipWhitespace(json, ref position);
                if (position != json.Length) Fail("document", "JSON 后存在多余内容。");
            }
            catch (PresetFormatException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new PresetFormatException("document", "JSON 格式无效。", ex);
            }

            RequireFields(root, "document", "schemaVersion", "kind", "id", "name",
                "description", "favorite", "adjustments", "curves");
            RequireInteger(root, "schemaVersion", "schemaVersion", PresetDocument.CurrentSchemaVersion,
                PresetDocument.CurrentSchemaVersion);
            string kind = RequireString(root, "kind", "kind");
            if (kind != PresetDocument.KindValue) Fail("kind", "不支持的预设类型。");
            string id = RequireString(root, "id", "id");
            ValidateId(id);
            string name = RequireString(root, "name", "name", true, MaxNameLength);
            string description = RequireString(root, "description", "description", false, MaxDescriptionLength);
            bool favorite = RequireBoolean(root, "favorite", "favorite");

            JsonObject adjustmentsObject = RequireObject(root, "adjustments", "adjustments");
            var adjustments = new PresetAdjustmentSettings();
            RequireFields(adjustmentsObject, "adjustments", GetAdjustmentNames());
            for (int i = 0; i < AdjustmentFields.Length; i++)
            {
                AdjustmentField field = AdjustmentFields[i];
                double value = ReadFiniteNumber(adjustmentsObject, field.Name, "adjustments." + field.Name);
                if (field.Integer && !IsIntegerToken(adjustmentsObject.Fields[field.Name]))
                    Fail("adjustments." + field.Name, "字段必须为 JSON 整数。");
                if (value < field.Min || value > field.Max)
                    Fail("adjustments." + field.Name, "字段超出允许范围。");
                field.Set(adjustments, value);
            }
            ValidateCrop(adjustments);

            JsonObject curvesObject = RequireObject(root, "curves", "curves");
            RequireFields(curvesObject, "curves", "master", "red", "green", "blue");
            var curves = new PresetCurves
            {
                Master = ReadCurve(curvesObject, "master", "curves.master"),
                Red = ReadCurve(curvesObject, "red", "curves.red"),
                Green = ReadCurve(curvesObject, "green", "curves.green"),
                Blue = ReadCurve(curvesObject, "blue", "curves.blue"),
            };

            return new PresetDocument
            {
                Id = id,
                Name = name,
                Description = description,
                Favorite = favorite,
                Adjustments = adjustments,
                Curves = curves,
            };
        }

        public static void Validate(PresetDocument document)
        {
            if (document == null) Fail("document", "预设不能为 null。");
            ValidateId(document.Id);
            ValidateText(document.Name, "name", true, MaxNameLength);
            ValidateText(document.Description ?? string.Empty, "description", false, MaxDescriptionLength);
            if (document.Adjustments == null) Fail("adjustments", "预设缺少调整参数。");
            foreach (AdjustmentField field in AdjustmentFields)
            {
                double value = field.Get(document.Adjustments);
                if (double.IsNaN(value) || double.IsInfinity(value))
                    Fail("adjustments." + field.Name, "数值必须为有限数。");
                if (value < field.Min || value > field.Max)
                    Fail("adjustments." + field.Name, "字段超出允许范围。");
                if (field.Integer && value != Math.Truncate(value))
                    Fail("adjustments." + field.Name, "字段必须为整数。");
            }
            ValidateCrop(document.Adjustments);
            if (document.Curves == null) Fail("curves", "预设缺少曲线。");
            ValidateCurve(document.Curves.Master, "curves.master");
            ValidateCurve(document.Curves.Red, "curves.red");
            ValidateCurve(document.Curves.Green, "curves.green");
            ValidateCurve(document.Curves.Blue, "curves.blue");
        }

        private static void ValidateCrop(PresetAdjustmentSettings a)
        {
            if (a.CropLeft + a.CropRight > 0.95)
                Fail("adjustments.crop", "左右裁剪后至少保留 5% 宽度。");
            if (a.CropTop + a.CropBottom > 0.95)
                Fail("adjustments.crop", "上下裁剪后至少保留 5% 高度。");
        }

        private static PresetCurve ReadCurve(JsonObject parent, string key, string path)
        {
            JsonObject curve = RequireObject(parent, key, path);
            RequireFields(curve, path, "points");
            var points = RequireArray(curve, "points", path + ".points");
            if (points.Count != 5) Fail(path + ".points", "曲线必须恰好包含 5 个结点。");
            var ys = new double[5];
            double previousX = -1;
            for (int i = 0; i < points.Count; i++)
            {
                string pointPath = path + ".points[" + i + "]";
                JsonObject point = points[i] as JsonObject;
                if (point == null) Fail(pointPath, "结点必须是对象。");
                RequireFields(point, pointPath, "x", "y");
                double x = ReadFiniteNumber(point, "x", pointPath + ".x");
                double y = ReadFiniteNumber(point, "y", pointPath + ".y");
                if (x < 0 || x > 1 || y < 0 || y > 1)
                    Fail(pointPath, "结点 x/y 必须在 [0,1] 内。");
                if (x <= previousX) Fail(pointPath + ".x", "结点 X 必须严格递增。");
                if (Math.Abs(x - CurveMath.KnotX[i]) > 0.0000001)
                    Fail(pointPath + ".x", "曲线 X 必须为 0、0.25、0.5、0.75、1。");
                previousX = x;
                ys[i] = y;
            }
            return PresetCurve.FromY(ys);
        }

        private static void ValidateCurve(PresetCurve curve, string path)
        {
            if (curve == null || curve.Y == null || curve.Y.Length != 5) Fail(path, "曲线必须恰好包含 5 个结点。");
            for (int i = 0; i < curve.Y.Length; i++)
            {
                double y = curve.Y[i];
                if (double.IsNaN(y) || double.IsInfinity(y) || y < 0 || y > 1)
                    Fail(path + ".points[" + i + "].y", "曲线 Y 必须是 [0,1] 内的有限数。");
            }
        }

        private static void ValidateId(string id)
        {
            Guid value;
            if (string.IsNullOrEmpty(id) || id.Length != 36 ||
                !Guid.TryParse(id, out value) || value == Guid.Empty ||
                !string.Equals(value.ToString("D"), id, StringComparison.OrdinalIgnoreCase))
                Fail("id", "id 必须为非空的标准 GUID。");
        }

        private static void ValidateText(string value, string path, bool required, int maximum)
        {
            if (value == null) Fail(path, "文本不能为 null。");
            if (required && string.IsNullOrWhiteSpace(value)) Fail(path, "名称不能为空。");
            if (value.Length > maximum) Fail(path, "文本超出长度限制。");
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                        Fail(path, "文本包含孤立代理项。");
                    i++;
                    continue;
                }
                if (char.IsLowSurrogate(c)) Fail(path, "文本包含孤立代理项。");
                if (char.IsControl(c))
                    Fail(path, "文本不能包含控制字符或孤立代理项。");
            }
            if (ContainsSensitiveText(value)) Fail(path, "文本不能包含 URL、路径或凭证。");
        }

        private static bool ContainsSensitiveText(string value)
        {
            string lower = value.ToLowerInvariant();
            if (lower.Contains("://") || lower.Contains("file:") || lower.Contains("data:") ||
                lower.Contains("ms-appx:") || lower.Contains("ms-appdata:") ||
                lower.Contains("bearer ") || lower.Contains("password=") ||
                lower.Contains("passwd=") || lower.Contains("api_key=") ||
                lower.Contains("apikey=") || lower.Contains("access_token=") ||
                lower.Contains("refresh_token=") || lower.Contains("secret=") ||
                lower.Contains("client_secret="))
                return true;
            if (value.IndexOf('\\') >= 0) return true;
            string trimmed = value.TrimStart();
            if (trimmed.StartsWith("/", StringComparison.Ordinal) ||
                trimmed.StartsWith("~/", StringComparison.Ordinal) ||
                trimmed.StartsWith("\\\\", StringComparison.Ordinal))
                return true;
            if (trimmed.Length >= 3 && char.IsLetter(trimmed[0]) && trimmed[1] == ':' &&
                (trimmed[2] == '/' || trimmed[2] == '\\'))
                return true;
            int at = value.IndexOf('@');
            if (at > 0 && at < value.Length - 1 && value.IndexOf('.', at) > at)
                return true;
            return false;
        }

        private static string RequireString(JsonObject parent, string key, string path,
            bool required = false, int maximum = MaxStringLength)
        {
            object value;
            if (!parent.Fields.TryGetValue(key, out value)) Fail(path, "缺少必填字段。");
            string text = value as string;
            if (text == null) Fail(path, "字段必须是字符串。");
            if (text.Length > maximum) Fail(path, "字符串超出长度限制。");
            ValidateText(text, path, required, maximum);
            return text;
        }

        private static bool RequireBoolean(JsonObject parent, string key, string path)
        {
            object value = parent.Fields[key];
            if (!(value is bool))
                Fail(path, "字段必须是布尔值。");
            return (bool)value;
        }

        private static double ReadFiniteNumber(JsonObject parent, string key, string path)
        {
            JsonNumber number = parent.Fields[key] as JsonNumber;
            if (number == null || double.IsNaN(number.Value) || double.IsInfinity(number.Value))
                Fail(path, "字段必须是有限数。");
            return number.Value;
        }

        private static void RequireInteger(JsonObject parent, string key, string path, double min, double max)
        {
            double value = ReadFiniteNumber(parent, key, path);
            if (!IsIntegerToken(parent.Fields[key])) Fail(path, "字段必须为 JSON 整数。");
            if (value < min || value > max) Fail(path, "不支持的版本。");
        }

        private static bool IsIntegerToken(object value)
        {
            string text = ((JsonNumber)value).Text;
            return text.IndexOf('.') < 0 && text.IndexOf('e') < 0 && text.IndexOf('E') < 0;
        }

        private static JsonObject RequireObject(JsonObject parent, string key, string path)
        {
            JsonObject value = parent.Fields[key] as JsonObject;
            if (value == null) Fail(path, "字段必须是对象。");
            return value;
        }

        private static List<object> RequireArray(JsonObject parent, string key, string path)
        {
            List<object> value = parent.Fields[key] as List<object>;
            if (value == null) Fail(path, "字段必须是数组。");
            return value;
        }

        private static void RequireFields(JsonObject value, string path, params string[] allowed)
        {
            if (value.Fields.Count != allowed.Length) Fail(path, "字段数量与契约不一致（存在缺失或未知字段）。");
            for (int i = 0; i < allowed.Length; i++)
            {
                if (!value.Fields.ContainsKey(allowed[i])) Fail(path, "字段数量与契约不一致（存在缺失或未知字段）。");
            }
        }

        private static string[] GetAdjustmentNames()
        {
            var names = new string[AdjustmentFields.Length];
            for (int i = 0; i < names.Length; i++) names[i] = AdjustmentFields[i].Name;
            return names;
        }

        private static JsonObject ReadObject(string text, ref int position, int depth)
        {
            if (depth > MaxDepth) Fail("document", "JSON 嵌套过深。");
            SkipWhitespace(text, ref position);
            if (position >= text.Length || text[position] != '{') Fail("document", "JSON 根必须是对象。");
            position++;
            var result = new JsonObject();
            SkipWhitespace(text, ref position);
            if (position < text.Length && text[position] == '}')
            {
                position++;
                return result;
            }
            while (true)
            {
                SkipWhitespace(text, ref position);
                string key = ReadString(text, ref position, depth);
                SkipWhitespace(text, ref position);
                Expect(text, ref position, ':');
                SkipWhitespace(text, ref position);
                object value = ReadValue(text, ref position, depth + 1);
                if (result.Fields.ContainsKey(key)) Fail("document", "JSON 包含重复字段。");
                result.Fields.Add(key, value);
                SkipWhitespace(text, ref position);
                if (position < text.Length && text[position] == '}')
                {
                    position++;
                    return result;
                }
                Expect(text, ref position, ',');
            }
        }

        private static object ReadValue(string text, ref int position, int depth)
        {
            if (depth > MaxDepth) Fail("document", "JSON 嵌套过深。");
            if (position >= text.Length) Fail("document", "JSON 意外结束。");
            char c = text[position];
            if (c == '{') return ReadObject(text, ref position, depth);
            if (c == '[') return ReadArray(text, ref position, depth);
            if (c == '"') return ReadString(text, ref position, depth);
            if (c == 't') { Literal(text, ref position, "true"); return true; }
            if (c == 'f') { Literal(text, ref position, "false"); return false; }
            if (c == 'n') { Literal(text, ref position, "null"); return null; }
            return ReadNumber(text, ref position);
        }

        private static List<object> ReadArray(string text, ref int position, int depth)
        {
            position++;
            var result = new List<object>();
            SkipWhitespace(text, ref position);
            if (position < text.Length && text[position] == ']')
            {
                position++;
                return result;
            }
            while (true)
            {
                result.Add(ReadValue(text, ref position, depth + 1));
                if (result.Count > MaxArrayItems) Fail("document", "JSON 数组过长。");
                SkipWhitespace(text, ref position);
                if (position < text.Length && text[position] == ']')
                {
                    position++;
                    return result;
                }
                Expect(text, ref position, ',');
            }
        }

        private static string ReadString(string text, ref int position, int depth)
        {
            Expect(text, ref position, '"');
            var result = new StringBuilder();
            while (position < text.Length)
            {
                char c = text[position++];
                if (c == '"') return result.ToString();
                if (c < 0x20) Fail("document", "JSON 字符串包含未转义控制字符。");
                if (c == '\\')
                {
                    if (position >= text.Length) Fail("document", "JSON 转义意外结束。");
                    char escape = text[position++];
                    switch (escape)
                    {
                        case '"': result.Append('"'); break;
                        case '\\': result.Append('\\'); break;
                        case '/': result.Append('/'); break;
                        case 'b': result.Append('\b'); break;
                        case 'f': result.Append('\f'); break;
                        case 'n': result.Append('\n'); break;
                        case 'r': result.Append('\r'); break;
                        case 't': result.Append('\t'); break;
                        case 'u':
                            char first = ReadHex(text, ref position);
                            if (char.IsHighSurrogate(first))
                            {
                                if (position + 2 > text.Length || text[position] != '\\' || text[position + 1] != 'u')
                                    Fail("document", "JSON 包含孤立代理项。");
                                position += 2;
                                char second = ReadHex(text, ref position);
                                if (!char.IsLowSurrogate(second)) Fail("document", "JSON 包含孤立代理项。");
                                result.Append(first).Append(second);
                            }
                            else if (char.IsLowSurrogate(first))
                            {
                                Fail("document", "JSON 包含孤立代理项。");
                            }
                            else
                            {
                                result.Append(first);
                            }
                            break;
                        default: Fail("document", "JSON 转义无效。"); break;
                    }
                }
                else if (char.IsHighSurrogate(c))
                {
                    if (position >= text.Length || !char.IsLowSurrogate(text[position]))
                        Fail("document", "JSON 包含孤立代理项。");
                    result.Append(c).Append(text[position++]);
                }
                else if (char.IsLowSurrogate(c))
                {
                    Fail("document", "JSON 包含孤立代理项。");
                }
                else
                {
                    result.Append(c);
                }
                if (result.Length > MaxStringLength) Fail("document", "JSON 字符串过长。");
            }
            Fail("document", "JSON 字符串意外结束。");
            return null;
        }

        private static char ReadHex(string text, ref int position)
        {
            if (position + 4 > text.Length) Fail("document", "JSON Unicode 转义不完整。");
            int value = 0;
            for (int i = 0; i < 4; i++)
            {
                char c = text[position++];
                int digit;
                if (c >= '0' && c <= '9') digit = c - '0';
                else if (c >= 'a' && c <= 'f') digit = c - 'a' + 10;
                else if (c >= 'A' && c <= 'F') digit = c - 'A' + 10;
                else { Fail("document", "JSON Unicode 转义无效。"); return '\0'; }
                value = value * 16 + digit;
            }
            return (char)value;
        }

        private static JsonNumber ReadNumber(string text, ref int position)
        {
            int start = position;
            if (text[position] == '-') position++;
            if (position >= text.Length) Fail("document", "JSON 数字不完整。");
            if (text[position] == '0')
            {
                position++;
                if (position < text.Length && char.IsDigit(text[position]))
                    Fail("document", "JSON 数字不能有前导零。");
            }
            else if (text[position] >= '1' && text[position] <= '9')
            {
                while (position < text.Length && char.IsDigit(text[position])) position++;
            }
            else Fail("document", "JSON 数字无效。");
            if (position < text.Length && text[position] == '.')
            {
                position++;
                int fraction = position;
                while (position < text.Length && char.IsDigit(text[position])) position++;
                if (fraction == position) Fail("document", "JSON 数字不完整。");
            }
            if (position < text.Length && (text[position] == 'e' || text[position] == 'E'))
            {
                position++;
                if (position < text.Length && (text[position] == '+' || text[position] == '-')) position++;
                int exponent = position;
                while (position < text.Length && char.IsDigit(text[position])) position++;
                if (exponent == position) Fail("document", "JSON 数字不完整。");
            }
            string token = text.Substring(start, position - start);
            double value;
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                double.IsNaN(value) || double.IsInfinity(value))
                Fail("document", "JSON 数字必须是有限数。");
            return new JsonNumber { Text = token, Value = value };
        }

        private static void SkipWhitespace(string text, ref int position)
        {
            while (position < text.Length && (text[position] == ' ' || text[position] == '\t' ||
                text[position] == '\r' || text[position] == '\n')) position++;
        }

        private static void Expect(string text, ref int position, char expected)
        {
            if (position >= text.Length || text[position] != expected) Fail("document", "JSON 格式无效。");
            position++;
        }

        private static void Literal(string text, ref int position, string literal)
        {
            if (position + literal.Length > text.Length ||
                string.CompareOrdinal(text, position, literal, 0, literal.Length) != 0)
                Fail("document", "JSON 字面量无效。");
            position += literal.Length;
        }

        private static void AppendCurve(StringBuilder output, string name, PresetCurve curve)
        {
            output.Append('"').Append(name).Append("\":{\"points\":[");
            for (int i = 0; i < 5; i++)
            {
                if (i != 0) output.Append(',');
                output.Append("{\"x\":");
                AppendNumber(output, CurveMath.KnotX[i]);
                output.Append(",\"y\":");
                AppendNumber(output, curve.Y[i]);
                output.Append('}');
            }
            output.Append("]}");
        }

        private static void AppendNumber(StringBuilder output, double value)
        {
            output.Append(value.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void AppendString(StringBuilder output, string value)
        {
            output.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': output.Append("\\\""); break;
                    case '\\': output.Append("\\\\"); break;
                    case '\b': output.Append("\\b"); break;
                    case '\f': output.Append("\\f"); break;
                    case '\n': output.Append("\\n"); break;
                    case '\r': output.Append("\\r"); break;
                    case '\t': output.Append("\\t"); break;
                    default:
                        if (c < 0x20) output.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else output.Append(c);
                        break;
                }
            }
            output.Append('"');
        }

        internal static void Fail(string field, string message)
        {
            throw new PresetFormatException(field, message);
        }
    }

    /// <summary>契约违规；Field 指向 JSON 字段，不包含原始输入或敏感值。</summary>
    public sealed class PresetFormatException : FormatException
    {
        public PresetFormatException(string field, string message)
            : base(message)
        {
            Field = field;
        }

        public PresetFormatException(string field, string message, Exception inner)
            : base(message, inner)
        {
            Field = field;
        }

        public string Field { get; private set; }
    }
}
