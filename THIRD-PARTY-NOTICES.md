# Third-party notices

ReTasked itself is MIT licensed ([LICENSE](LICENSE)). It ships these third-party components. The program has no NuGet packages besides the .NET runtime itself (`tools/licence-check.ps1` fails the release if a shipped project locks one that is not listed here).

| Component | Licence | Where |
|---|---|---|
| .NET runtime and libraries (self-contained), Microsoft | MIT | `THIRD-PARTY-NOTICES-DOTNET.txt` in the install folder carries the full notices of the runtime |
| Windows Presentation Foundation (WPF) and its resource libraries, Microsoft | MIT | in the install folder |
| Microsoft.Windows.SDK.NET and WinRT.Runtime (C#/WinRT projections), Microsoft | MIT | in the install folder |
| NSIS installer stub, Nullsoft Scriptable Install System | zlib/libpng | `ReTasked-<version>-setup-x64.exe` |
| Microsoft.NET.ILLink.Tasks | MIT | build-time only, nothing of it ships |

Icons and the app logo are drawn for this project (MIT).
