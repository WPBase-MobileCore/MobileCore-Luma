# Lumia Lightroom

A Lightroom-style photo editor for Windows Phone 8.1 Runtime AppX and Windows 10 Mobile,
built with C#, XAML, and Win2D.

## Features

- Photo library browsing with camera-roll and all-picture sources
- Full-screen preview with compare, crop, rotate, and undo
- Exposure, contrast, highlights, shadows, color, curves, detail, LUT, blur, mosaic, and vignette controls
- Text and sticker overlay layers
- JPEG, PNG, and other export options supported by the editor
- Local works library for exported images
- Shared Core for photo models, editing services, history, cache, and works storage
- Separate WP8.1 classic shell and Win10 Mobile shell

The two shells intentionally use different XAML trees. The WP8.1 shell keeps the classic
phone layout and controls; the Win10 Mobile shell restores the original Win10/UWP layout,
including its denser Fluent-style presentation. They share the backend, but they are built
and packaged separately because WP8.1 Runtime and UWP are different app runtimes.

The prioritized capability gap list is maintained in [`docs/feature-gap-roadmap.md`](docs/feature-gap-roadmap.md).

## Build

Open `LumiaLightroom.sln` in Visual Studio 2017 (or VS2015 with the Windows Phone 8.1
and UWP tools installed). The solution contains:

- `LumiaLightroom.Core`: shared `.shproj` backend
- `LumiaLightroom`: WP8.1 Runtime classic shell
- `LumiaLightroom.Win10M`: Win10 Mobile/UWP shell

The WP8.1 shell is VS2015/MSBuild 14 compatible and uses C# 6 syntax. The Win10 Mobile shell
needs the VS2015 UWP tools (or a newer Visual Studio installation) in addition to the phone
templates. The supported package architectures are `x86` and `ARM`. Select the corresponding shell as the
startup project when deploying to a phone or emulator; there is no cross-runtime XAML switch
inside one AppX.

The WP8.1 project uses `Win2D.win81` `1.21.0`. The Win10 Mobile project uses `Win2D.uwp` `1.20.0`
to retain compatibility with the last W10M release. Build both shells with the VS2017 MSBuild
toolchain, for example:

```powershell
MSBuild LumiaLightroom.sln /t:Rebuild /p:Configuration=Debug /p:Platform=ARM
```

To generate local debug AppX packages, build each shell with
`GenerateAppxPackageOnBuild=true`. The packages are unsigned because the original development
certificate is not checked in; install the matching debug VCLibs dependency on a test device.

The signing certificate is intentionally excluded from source control. Visual Studio can create a
local development certificate, or set `PackageCertificateKeyFile` to a certificate available on
the build machine before packaging.

## License

No license has been selected yet.
