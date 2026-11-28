# Third-party notices

Crisps Optimizer's own source code is licensed under the MIT License (see `LICENSE`).

The release packages are self-contained: next to the application they include the runtime
components listed below, unmodified, so that nothing has to be installed on the target machine.
Each component remains under its own license.

| Component | Version | Copyright | License |
| --- | --- | --- | --- |
| .NET Runtime (`Microsoft.NETCore.App`) | 10.0 | © .NET Foundation and Contributors | [MIT](https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) · [third-party notices](https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT) |
| Windows App SDK runtime, including WinUI 3 (`Microsoft.WindowsAppSDK.*`) | 2.7.0 | © Microsoft Corporation | [Microsoft Software License Terms – Microsoft Windows App SDK](https://www.nuget.org/packages/Microsoft.WindowsAppSDK.WinUI/2.7.0/License) |
| Microsoft Edge WebView2 SDK loader (`Microsoft.Web.WebView2`), a dependency of WinUI 3 | 1.0.3719.77 | © Microsoft Corporation | [BSD-style license](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3719.77/License) |
| C#/WinRT runtime (`WinRT.Runtime`, `Microsoft.Windows.SDK.NET`) | – | © Microsoft Corporation | [MIT](https://github.com/microsoft/CsWinRT/blob/master/LICENSE) |
| CommunityToolkit.Mvvm | 8.4.2 | © .NET Foundation and Contributors | [MIT](https://github.com/CommunityToolkit/dotnet/blob/main/License.md) |

The application also calls, but does not include, the NVIDIA driver's NVAPI interface
(through `nvapi64.dll`, which is installed with the NVIDIA display driver).

Minecraft is a trademark of Mojang Synergies AB. This project is not an official Minecraft product
and is not approved by or associated with Mojang or Microsoft.
