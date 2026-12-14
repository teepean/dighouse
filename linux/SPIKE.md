# Linux app spike: findings

Tried on CachyOS (Arch), KDE Plasma on Wayland, an NVIDIA RTX 3090 (and an AMD iGPU), .NET 10, Avalonia 12.2.1.

## The web view: Avalonia.Controls.WebView (chosen)

- **Licence:** MIT; it depends on Avalonia only. On Linux it drives WebKitGTK 4.1 (installed with the desktop).
- **It works:** the Windows app's own pages, unchanged, render in it. MapLibre's New project map (`spike/map.png`)
  and the three.js 3D view (`spike/3d.png`, WebGL) both draw.
- **Messages:** the pages speak to `window.chrome.webview` (WebView2's bridge). A short script put in front of each page
  provides it on top of Avalonia's `invokeCSharpAction` (page to app) and `InvokeScript` (app to page). A round trip
  works: the map page says `ready`, the app sends `go`, the map moves, the page reports its `camera`.
- **Serving the pages:** Avalonia's web view can watch requests but not answer them, so the app serves `Web/` from
  127.0.0.1 on a port the system picks, under a random path, and adds the bridge to each HTML page.
- **One catch:** WebKitGTK's GPU-buffer renderer draws nothing on this NVIDIA card ("Failed to create GBM buffer").
  The app turns it off at start (`WEBKIT_DISABLE_DMABUF_RENDERER=1`, through libc's setenv, since .NET's own
  SetEnvironmentVariable does not reach native code on Linux) unless the person has set it.
- **Wayland:** the app runs through XWayland, which every mainstream Wayland desktop provides. Avalonia's own Wayland
  backend was not needed. **Without XWayland the app does not open** (tried with DISPLAY unset: "XOpenDisplay failed").
- **No WebKitGTK:** the app checks that `libwebkit2gtk-4.1.so.0` loads before it makes a web view; if it does not, or the
  view or its page server fails to start, the page says "The map and 3D views need WebKitGTK, which did not start." and
  the rest of the app goes on.

Not tried, since the first candidate worked: WebViewControl-Avalonia (its newer releases dropped the bundled Chromium
for the system's web view, which on Linux is WebKitGTK anyway), and opening the pages in the system browser.

## Updates

Velopack 1.2.161 supports Linux and AppImages (its README; `AppImagePath`, `IsLinux` in its library). Building an
AppImage with `vpk pack` and updating it in place is left to the packaging step.

## Start-up

The spike's `DIGHOUSE_SPIKE=3d` or `=map` opens that page at start, for a look without clicking. It goes when the real
screens come.
