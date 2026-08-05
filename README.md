# Lumia Lightroom

A Lightroom-style photo editor for Windows 10 UWP, built with C#, XAML, Win2D, and the native UWP controls.

## Features

- Photo library browsing with camera-roll and all-picture sources
- Full-screen preview with compare, crop, rotate, and undo
- Exposure, contrast, highlights, shadows, color, curves, detail, LUT, blur, mosaic, and vignette controls
- Text and sticker overlay layers
- JPEG, PNG, and other export options supported by the editor
- Local works library for exported images
- Native Fluent-style shell with a compact navigation pane and bottom CommandBar

The prioritized capability gap list is maintained in [`docs/feature-gap-roadmap.md`](docs/feature-gap-roadmap.md).

## Build

Open `LumiaLightroom.sln` in Visual Studio with UWP support installed. The project targets Windows 10 SDK `10.0.19041.0` with a minimum version of `10.0.15063.0`.

The signing certificate is intentionally excluded from source control. Visual Studio can create a local development certificate, or set `PackageCertificateKeyFile` to a certificate available on the build machine before packaging.

## License

No license has been selected yet.
