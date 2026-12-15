# WPF desktop presentation

The normal home is `WpfHomePresentation`, mounted through one `ElementHost` in
`RemoteForm`. It does not construct the old home layout. WPF owns layout,
keyboard navigation, icons and visual state. Below the host, a clipped native
panel retains the existing command/state controls for interoperability with the
session controller. Source events synchronize inputs and command availability;
no polling or independent authentication/settings model is introduced.

`WpfDesign` contains shared templates, vector paths and colors for home,
settings and popups. Resources are C# raw XAML strings so both the app and the
existing regression project compile identical resources without separate build
items. Animations honor `SystemParameters.ClientAreaAnimation`. High contrast
uses the native home/settings/tray fallback. The existing native UI regression
checks continue to exercise that fallback explicitly.

Settings retain the existing validation, persistence and revocation handlers.
Bindings are released when changing pages or disposing the presentation. Password
input identity survives page changes even while its value is temporarily shown.
The entire WPF workspace follows the native busy/disabled state during saves.

The shell integration remains `NotifyIcon`; `WpfTrayPresentation` snapshots its
existing actions when opening a WPF context menu. WPF MousePoint placement uses
the cursor's monitor and popup constraints. History uses the same menu templates
and clears its popup on disposal. The remote viewer and transport remain native.

## Verification

- `dotnet build app/RemoteConnect.csproj -c Release -r win-x64`
- `dotnet run --project tests/stream/StreamTests.csproj -c Release` (Windows)
- `node --test tests/direct.mjs`

`WpfUiChecks` exercises actual XAML loading, two-way input state, masked/revealed
passwords across tab changes, single command dispatch, busy state, lifecycle,
responsive cards, real updater percentages and tray availability/check state.
With `FLAMESUPPORT_UI_PREVIEW=1`, it renders WPF via `RenderTargetBitmap` (native
DrawToBitmap does not capture ElementHost reliably). CI uploads PNG previews
before packaging and release. Existing transport/security/updater regressions
remain in the suite.

Linux can cross-compile this code but cannot execute WindowsDesktop tests.
Physical mixed-DPI displays, taskbar positioning, Narrator and interactive
keyboard traversal still require a Windows desktop review; CI screenshots do
not establish that those hardware-specific interactions have been verified.

## Home visual system and brand

The home uses its own compact presentation styles on top of the shared control
contracts. At narrow widths the connection card precedes the device card so the
primary action remains in the first viewport. At wider widths the two cards
share a row and height. The introductory text and header availability badge
collapse when space is limited. Availability comes from the existing connection
state; the device name comes from the local machine.

`AppBrand` is the canonical WPF logo provider. It copies and freezes the existing
embedded executable ICO used by `FlameMark.AppIcon`; no independently drawn flame
is maintained. Home, footer, settings, tray popup, native brand controls, title
bars, installers and the service executable share that asset. The tray keeps the
brand during incoming sessions; status remains visible in the menu and tooltip.
