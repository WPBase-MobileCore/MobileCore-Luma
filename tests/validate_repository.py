#!/usr/bin/env python3
"""Fast repository contracts for MobileCore Luma.

These checks run on Linux and deliberately do not claim that a Windows build,
APPX installation, OAuth flow, or device gesture test has run.
"""
from __future__ import annotations

import json
from pathlib import Path
import re
import sys
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
WP = ROOT / "src" / "LumiaLightroom"
UWP = ROOT / "src" / "LumiaLightroom.Win10M"
EXPECTED_IDENTITIES = {
    WP / "Package.appxmanifest": ("MobileCore.Luma.WP81", "CN=MegaApp-UwpProbe-Test", "0.3.18.7"),
    UWP / "Package.appxmanifest": ("MobileCore.Luma", "CN=MegaApp-UwpProbe-Test", "0.3.18.4"),
}
PRODUCT_ID = "b7e2a1f3-4c5d-6e7f-8a9b-0c1d2e3f4a5b"


def check(condition: bool, message: str) -> None:
    if not condition:
        raise AssertionError(message)


def local_name(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def validate_manifest(path: Path, expected: tuple[str, str, str]) -> None:
    root = ET.parse(path).getroot()
    identities = [node for node in root.iter() if local_name(node.tag) == "Identity"]
    check(len(identities) == 1, f"{path}: expected one Identity")
    identity = identities[0]
    actual = (identity.get("Name"), identity.get("Publisher"), identity.get("Version"))
    check(actual == expected, f"{path}: identity changed: {actual} != {expected}")
    displays = [node for node in root.iter() if local_name(node.tag) in {"DisplayName", "PublisherDisplayName"}]
    check(any((node.text or "") == "MobileCore Luma" for node in displays), f"{path}: product display name missing")
    check(not any((node.text or "") == "Lumia Lightroom" for node in displays), f"{path}: legacy display name remains")
    phone = [node for node in root.iter() if local_name(node.tag) == "PhoneIdentity"]
    check(len(phone) == 1 and phone[0].get("PhoneProductId", "").lower() == PRODUCT_ID,
          f"{path}: PhoneProductId changed")
    if path.parent == WP:
        minimum = [node for node in root.iter() if local_name(node.tag) == "OSMinVersion"]
        check(len(minimum) == 1 and minimum[0].text == "6.3.1", f"{path}: WP81 minimum changed")
    else:
        families = [node for node in root.iter() if local_name(node.tag) == "TargetDeviceFamily"]
        check(len(families) == 1 and families[0].get("MinVersion") == "10.0.10240.0",
              f"{path}: UWP minimum changed")
    protocols = [node for node in root.iter() if local_name(node.tag) == "Protocol"]
    check(any((node.get("Name") or "").lower() == "luma" for node in protocols),
          f"{path}: luma protocol activation missing")
    capabilities = [node for node in root.iter() if local_name(node.tag) == "Capability"]
    check(any((node.get("Name") or "").lower() == "internetclient" for node in capabilities),
          f"{path}: internetClient capability missing")


def validate_integration_contract() -> None:
    uwp_project = (UWP / "LumiaLightroom.Win10M.csproj").read_text(encoding="utf-8")
    wp_project = (WP / "LumiaLightroom.csproj").read_text(encoding="utf-8")
    for include in (
        r"Services\MobileCoreRuntime.cs", r"Services\UwpSocialService.cs",
        r"Views\AccountPage.xaml", r"Views\SharePage.xaml",
        r"mobilecore.config.json", r"submodules\MobileCore-SDK",
    ):
        check(include in uwp_project, f"UWP project missing integration entry: {include}")
    for include in (
        r"MobileCore\Wp81*.cs", r"Services\Wp81*.cs", r"Views\AccountPage.xaml",
        r"Views\Wp81SharePage.xaml", r"Views\SharedPhotoPage.xaml", r"mobilecore.config.json", "Newtonsoft.Json",
    ):
        check(include in wp_project, f"WP81 project missing integration entry: {include}")
    for client in (WP, UWP):
        home = (client / "Views" / "HomePage.xaml").read_text(encoding="utf-8")
        check('Tag="account"' in home and 'Tag="share"' in home,
              f"{client.name}: account/share navigation missing")
        check('Symbol="FavoriteStar"' not in home and 'Symbol="Share"' not in home,
              f"{client.name}: SymbolIcon uses values unavailable on the minimum OS")
        if client == WP:
            for path in (WP / "Views").glob("*.xaml"):
                check('FontFamily="Segoe MDL2 Assets"' not in path.read_text(encoding="utf-8"),
                      f"WP81 must use Segoe UI Symbol rather than the Windows 10 icon font: {path.name}")
        app = (client / "App.xaml.cs").read_text(encoding="utf-8")
        check("LumaSharePolicy.TryGetActivationRoute" in app,
              f"{client.name}: protocol activation must use the strict route allowlist")
    policy = (WP / "MobileCore" / "LumaSharePolicy.cs").read_text(encoding="utf-8")
    for token in ("TryGetActivationRoute", "Guid.TryParseExact", "uri.Query.Length == 0", "id == Guid.Empty"):
        check(token in policy, f"Activation route policy missing: {token}")
    for token in ("TryParseContentDeepLink", "share_ref=", "ShareRefPattern"):
        check(token in policy, f"Cross-device deep-link policy missing: {token}")
    check((WP / "MobileCore" / "Wp81MegaSystemShare.cs").is_file(), "WP8.1 system-share projection is missing")
    for name in ("PresetPage.xaml.cs", "Wp81SharePage.xaml.cs"):
        text = (WP / "Views" / name).read_text(encoding="utf-8")
        for token in ("DataTransferManager.GetForCurrentView", "ShowShareUI", "MegaSystemShare.CreatePackage"):
            check(token in text, f"WP8.1 share surface {name} missing {token}")
    check(r"Views\SharedPhotoPage.xaml" in uwp_project, "UWP project must link the shared photo resolver page")
    interface = (WP / "MobileCore" / "ILumaSocialService.cs").read_text(encoding="utf-8")
    check("ResolveSharedContentAsync" in interface, "Social interface missing cross-device resolver")
    check("public string Warning" in interface, "Share draft must expose partial-success warnings")
    for service in (WP / "Services" / "Wp81SocialService.cs", UWP / "Services" / "UwpSocialService.cs"):
        text = service.read_text(encoding="utf-8")
        for token in ("ResolveSharedContentAsync", "Channel = \"system\"", "Audience = \"public\"",
                      "TryBuildDeepLink", "SameCanonicalContent", "DateParseHandling = DateParseHandling.None",
                      "Warning = warning"):
            check(token in text, f"{service.name}: resolver/share contract missing {token}")
    wp_social = (WP / "Services" / "Wp81SocialService.cs").read_text(encoding="utf-8")
    start = wp_social.index("public async Task<LumaResolvedContent> ResolveSharedContentAsync")
    brace = wp_social.index("{", start)
    depth = 0
    end = brace
    for index in range(brace, len(wp_social)):
        if wp_social[index] == "{": depth += 1
        elif wp_social[index] == "}":
            depth -= 1
            if depth == 0:
                end = index + 1
                break
    resolver_body = wp_social[brace:end]
    for write_call in ("CreateShareAsync", "RegisterContentAsync", "PublishDynamicCardShareAsync", "RevokeShareAsync"):
        check(write_call not in resolver_body, f"WP81 resolver must be read-only; found {write_call}")


def validate_xaml() -> None:
    files = [p for p in (ROOT / "src").rglob("*.xaml") if not {"obj", "bin", "AppPackages"}.intersection(p.parts)]
    check(len(files) >= 20, "Expected both client XAML trees")
    for path in files:
        try:
            ET.parse(path)
        except ET.ParseError as error:
            raise AssertionError(f"Malformed XAML {path}: {error}") from error
        text = path.read_text(encoding="utf-8")
        check('TargetType="Slider"' not in text, f"{path}: native Slider style bypasses TouchSlider arbitration")
        check("Lumia Lightroom" not in text, f"{path}: legacy product name remains")


def validate_touch_contract() -> None:
    shared = WP / "Controls" / "TouchSlider.cs"
    check(shared.is_file(), "Shared TouchSlider is missing")
    text = shared.read_text(encoding="utf-8")
    for token in ("GestureState.Pending", "GestureState.Horizontal", "GestureState.Vertical",
                  "DirectionThreshold", "CapturePointer", "PointerCaptureLost", "PointerCanceled",
                  "EditGeneration", "PushHistory()", "ChangeView", "Windows.Foundation"):
        check(token in text, f"TouchSlider missing gesture contract: {token}")
    check("ApplyDrag(pt.Y)" not in text, "TouchSlider must not change value on press")
    project = (UWP / "LumiaLightroom.Win10M.csproj").read_text(encoding="utf-8")
    check(r"..\LumiaLightroom\Controls\TouchSlider.cs" in project, "UWP must link the shared TouchSlider")
    check(not (UWP / "Controls" / "TouchSlider.cs").exists(), "Duplicate UWP TouchSlider can drift from shared behavior")
    for client in (WP, UWP):
        for name in ("EditPage.xaml", "EffectsPage.xaml", "ExportPage.xaml", "LayersPage.xaml"):
            path = client / "Views" / name
            check(path.is_file(), f"Missing editor surface {path}")
        preview = (client / "Views" / "PreviewControl.xaml.cs").read_text(encoding="utf-8")
        for token in ("_pointerId", "EditGeneration", "CancelInteractions", "PushHistory()",
                      "Leading + trailing throttle", "_lastFastInvalidate"):
            check(token in preview, f"{client.name} PreviewControl missing {token}")
        curve = (client / "Views" / "CurveControl.xaml.cs").read_text(encoding="utf-8")
        curve_xaml = (client / "Views" / "CurveControl.xaml").read_text(encoding="utf-8")
        for token in ("_pointerId", "EditGeneration", "PushHistory()", "PointerCaptureLost"):
            check(token in curve or token in curve_xaml, f"{client.name} CurveControl missing {token}")


def validate_assets() -> None:
    expected = {
        "Square44x44Logo.png": (44, 44),
        "Square71x71Logo.png": (71, 71),
        "Square150x150Logo.png": (150, 150),
        "Square310x310Logo.png": (310, 310),
        "StoreLogo.png": (50, 50),
        "Wide310x150Logo.png": (310, 150),
        "SplashScreen.png": (480, 800),
    }
    for name, size in expected.items():
        path = WP / "Assets" / name
        check(path.is_file() and path.stat().st_size > 100, f"Missing brand asset {path}")
        data = path.read_bytes()
        check(data[:8] == b"\x89PNG\r\n\x1a\n", f"Not PNG: {path}")
        width = int.from_bytes(data[16:20], "big")
        height = int.from_bytes(data[20:24], "big")
        check((width, height) == size, f"Unexpected dimensions for {path}: {width}x{height}")
    splash = UWP / "Assets" / "SplashScreen.png"
    data = splash.read_bytes()
    check((int.from_bytes(data[16:20], "big"), int.from_bytes(data[20:24], "big")) == (620, 300),
          "UWP splash dimensions changed")


def validate_no_secrets() -> None:
    forbidden = (re.compile(r"BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY"), re.compile(r"gh[pousr]_[A-Za-z0-9]{30,}"))
    for path in ROOT.rglob("*"):
        if not path.is_file() or ".git" in path.parts or "obj" in path.parts or "bin" in path.parts:
            continue
        if path.suffix.lower() not in {".cs", ".xaml", ".md", ".json", ".yml", ".yaml", ".ps1", ".py", ".csproj", ".appxmanifest"}:
            continue
        text = path.read_text(encoding="utf-8", errors="ignore")
        for pattern in forbidden:
            check(not pattern.search(text), f"Potential credential material in {path}")


def main() -> int:
    for path, expected in EXPECTED_IDENTITIES.items():
        validate_manifest(path, expected)
    validate_xaml()
    validate_touch_contract()
    validate_assets()
    validate_integration_contract()
    validate_no_secrets()
    print("PASS: manifests preserve identity; XAML parses; shared touch contracts exist; brand assets valid; no obvious credentials.")
    print("NOT RUN: C# compile, Windows/APPX build, device startup, OAuth, Social, and real touch gestures.")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (AssertionError, OSError, ET.ParseError) as error:
        print(f"FAIL: {error}", file=sys.stderr)
        sys.exit(1)
