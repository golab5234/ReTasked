# Package manifests

`tools/update-packaging.ps1` writes these files from the checksums of a published release. The workflow `winget.yml` runs it after each release and pushes a branch with the result. Do not edit them by hand.

| Folder | For | Edition |
| --- | --- | --- |
| `winget/` | Windows Package Manager, `golab5234.ReTasked` | Slim installer, with the .NET Desktop Runtime 10 as a dependency |
| `scoop/` | Scoop | Slim portable ZIP |

Check them:

```powershell
winget validate --manifest packaging/winget
```

The winget package is not in the public catalogue yet. A submission is a pull request to [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) with the three files in `manifests/g/golab5234/ReTasked/<version>/`. When it happens is part of the [code signing policy](../CODE_SIGNING.md).
