# Gooble

Gooble is a Windows browser built with WPF and Microsoft Edge WebView2. It supports tabs, address-bar search, bookmarks, and light and dark themes.

## Build and run

Install Visual Studio with the **.NET desktop development** workload and the **.NET Framework 4.8 targeting pack**. Running Gooble also requires the **Microsoft Edge WebView2 Runtime**.

Open `Gooble.sln` in Visual Studio and press **F5**, or build from a Visual Studio Developer Command Prompt:

```bat
msbuild Gooble.sln -restore -p:RestorePackagesConfig=true -p:Configuration=Release
Gooble\bin\Release\Gooble.exe
```

## Shortcuts

| Shortcut | Action |
| --- | --- |
| Ctrl+L | Focus the address bar |
| Ctrl+T / Ctrl+W | Open or close a tab |
| Ctrl+Tab / Ctrl+Shift+Tab | Switch tabs |
| Ctrl+R / F5 | Reload the page |
| Alt+Left / Alt+Right | Go back or forward |
| Ctrl+D | Toggle the bookmark for the current page |
| Ctrl+Shift+O | Open bookmarks |
