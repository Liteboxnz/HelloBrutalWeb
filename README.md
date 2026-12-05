# HelloBrutal.Web

A minimal [BRUTAL](https://github.com/ahwootech/BRUTAL) project that runs in the browser and publishes to [itch.io](https://itch.io). It shows the same loading page as the Autumn web build, then draws a spinning cube with WebGPU.

This folder stands on its own. It is not part of `Autumn.sln`, so you can copy it out and start a new game from it.

![Spinning cube in the browser](preview/browser.png)

## Requirements

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- The WebAssembly workload: `dotnet workload install wasm-tools`
- A current browser with WebGPU (Chrome, Edge, or Firefox)

Web builds target `net11.0-browser`. The .NET 11 wasm workload ships Emscripten 6, which uses the `emdawnwebgpu` port. That is what `LiteboxNZ.Brutal.WebGPU` binds.

## Run

From this folder:

```sh
dotnet run
```

`dotnet run` serves the site and opens a browser. The page stays on the Brutal loader until the first WebGPU frame is presented. Open the browser console if the status line stops on an error. `file://` will not run the build; the page has to be served.

## Publish for itch.io

This is the same shape as Autumn's web publish. From this folder:

```sh
dotnet publish -c Release
```

The static site lands at:

```text
bin/Release/net11.0-browser/publish/wwwroot
```

`index.html` has to be at the root of the zip itch.io plays. Zip the contents of `wwwroot`, including `_framework` and `branding`. Gzip and brotli copies are turned off in the project file so those duplicates are not in the upload.

PowerShell, from the `wwwroot` folder:

```powershell
Compress-Archive -Path * -DestinationPath ..\hello-brutal-web.zip -Force
```

Install [butler](https://itch.io/docs/butler/installing.html), then push the zip to the HTML channel:

```sh
butler push hello-brutal-web.zip your-user/your-game:html5
```

On the itch.io edit page, set the project kind to HTML. Butler's target is `your-user/your-game:html5`. The channel name after the colon is the one itch.io shows for browser builds.

The Autumn editor does the same steps for `Brutal.Autumn.Web`: `dotnet publish -c Release`, zip the folder that contains `index.html`, then `butler push` that zip to `<user>/<game>:html5`.

## Upload on itch.io

You can upload that same site from the itch.io edit page.

1. Click **Publish** on the project. Visual Studio runs `Properties/PublishProfiles/FolderProfile.pubxml` and writes the site to `bin\Release\net11.0-browser\browser-wasm\publish\wwwroot`.
2. Zip the contents of that `wwwroot` folder. `index.html` has to sit at the root of the zip, with `_framework` and `branding` beside it.
3. On the itch.io edit page, upload the zip and set the target to **HTML**. Mark the file as one that will be played in the browser.

## Where to change things

- `wwwroot/index.html` is the loader. The logo is `wwwroot/branding/LOGO_BRUTAL_WHT.png`.
- `wwwroot/main.js` boots the .NET runtime, hides the loader, and calls `FrameLoop.Tick` every frame.
- `Program.cs` is `Main`. `FrameLoop.Tick` is the `[JSExport]` the page calls.
- `CubeRenderer.cs` asks for a WebGPU device from `#canvas` and draws the cube.
- `Shaders/Cube.wgsl` is embedded and compiled on the device. The shader remaps OpenGL clip depth into WebGPU's 0..1 range.

## Built with BRUTAL

BRUTAL is the free and open source C# game development framework by [Ahwoo Limited](https://www.ahwoo.com/).

BRUTAL is Copyright (c) 2024 Ahwoo Limited and is used here under the BRUTAL License v1.0. See `LICENSE.txt` in the BRUTAL repository for the full terms.

`LiteboxNZ.Brutal.WebGPU` is the browser WebGPU binding used by the Autumn web build. Ahwoo supports the desktop libraries. The WebGPU package is published separately.
