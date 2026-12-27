using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MegaApp.Sdk.Uwp
{
    /// <summary>
    /// WP8.1 portable Newtonsoft builds do not expose DuplicatePropertyNameHandling
    /// or JsonException. Keep the protocol's duplicate-key rejection by checking
    /// property names while the reader advances through each JSON object.
    /// </summary>
    internal static class Wp81Json
    {
        public static JObject ParseObject(string json)
        {
            using (var reader = new DuplicateRejectingJsonTextReader(new StringReader(json)))
            {
                reader.DateParseHandling = DateParseHandling.None;
                return JObject.Load(reader);
            }
        }

        private sealed class DuplicateRejectingJsonTextReader : JsonTextReader
        {
            private readonly Stack<HashSet<string>> _objects = new Stack<HashSet<string>>();

            public DuplicateRejectingJsonTextReader(TextReader reader) : base(reader) { }

            public override bool Read()
            {
                if (!base.Read()) return false;
                if (TokenType == JsonToken.StartObject)
                    _objects.Push(new HashSet<string>(StringComparer.Ordinal));
                else if (TokenType == JsonToken.EndObject)
                    _objects.Pop();
                else if (TokenType == JsonToken.PropertyName && _objects.Count > 0 &&
                    !_objects.Peek().Add((string)Value))
                    throw new JsonReaderException("Duplicate JSON property: " + Value);
                return true;
            }
        }
    }
}
