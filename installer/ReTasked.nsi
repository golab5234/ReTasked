; ReTasked installer (NSIS 3.12+ ; pinned 3.13.0 in CI). Per-user: nothing is written outside HKCU and the user's own folders.
; ZERO plugins on purpose: no MUI, nsDialogs, System::Call, nsExec, LangDLL. Every plugin DLL extracted to $PLUGINSDIR is one more
; unsigned PE file for Smart App Control and SignPath will not sign it. tools/build-installer.ps1 and the test M1_023 refuse a "::" call.
;
; Defines (tools/build-installer.ps1 passes them):
;   VERSION        x.y.z (required)         SRCDIR   folder with the published program (required)
;   FILES_INSTALL / FILES_UNINSTALL         generated .nsh lists of File and Delete lines (required)
;   OUTDIR / OUTNAME  output folder (default .) and file name (default ReTasked-${VERSION}-setup-x64.exe)
;   EXPORT_UNINST  <path>  pass 1 of the signed route: also copies the generated uninstaller to <path> (!uninstfinalize)
;   IMPORT_UNINST  <path>  pass 2: packs the (signed) uninstaller from <path> with File and compiles no uninstaller code
;   TEST_NAMES     test runs use other registry and shortcut names so a real installation is never touched

Unicode true
ManifestDPIAware true
!ifdef TEST_NAMES
  SetCompressor zlib ; test builds are never published: build fast
!else
  SetCompressor /SOLID lzma
  SetCompressorDictSize 32
!endif

!ifndef VERSION
  !error "VERSION is not defined"
!endif
!ifndef SRCDIR
  !error "SRCDIR is not defined"
!endif
!ifndef FILES_INSTALL
  !error "FILES_INSTALL is not defined"
!endif
!ifndef FILES_UNINSTALL
  !error "FILES_UNINSTALL is not defined"
!endif
!ifndef OUTNAME
  !define OUTNAME "ReTasked-${VERSION}-setup-x64.exe"
!endif
!ifndef OUTDIR
  !define OUTDIR "."
!endif

!ifdef TEST_NAMES
  !define APPNAME "ReTasked (test)"
  !define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ReTasked-Test"
  !define APPKEY "Software\ReTasked-Test"
  !define PROGID "ReTasked.MacroTest"
  !define EXT ".retasktest"
  !define LNKNAME "ReTasked (test).lnk"
  !define DATADIR "$LOCALAPPDATA\ReTasked-Test"
!else
  !define APPNAME "ReTasked"
  !define UNKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ReTasked"
  !define APPKEY "Software\ReTasked"
  !define PROGID "ReTasked.Macro"
  !define EXT ".retask"
  !define LNKNAME "ReTasked.lnk"
  !define DATADIR "$LOCALAPPDATA\ReTasked"
!endif

!include "LogicLib.nsh"
!include "Sections.nsh"

Name "${APPNAME}"
OutFile "${OUTDIR}\${OUTNAME}"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\ReTasked"
InstallDirRegKey HKCU "${APPKEY}" "InstallDir"
BrandingText "ReTasked ${VERSION}"
Icon "..\assets\app.ico"
UninstallIcon "..\assets\app.ico"
ShowInstDetails show
ShowUninstDetails show

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "ReTasked"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "CompanyName" "ReTasked contributors"
VIAddVersionKey "LegalCopyright" "MIT License, Copyright (c) 2026 ReTasked contributors"
VIAddVersionKey "FileDescription" "ReTasked setup"
VIAddVersionKey "OriginalFilename" "${OUTNAME}"

; The language follows the Windows UI language (the first language below is the fallback).
LoadLanguageFile "${NSISDIR}\Contrib\Language files\English.nlf"
LoadLanguageFile "${NSISDIR}\Contrib\Language files\Polish.nlf"
!include "lang\english.nsh"
!include "lang\polish.nsh"

LicenseLangString MitText ${LANG_ENGLISH} "..\LICENSE"
LicenseLangString MitText ${LANG_POLISH} "..\LICENSE"
LicenseLangString PrivacyText ${LANG_ENGLISH} "privacy-en.txt"
LicenseLangString PrivacyText ${LANG_POLISH} "privacy-pl.txt"

PageEx license
  LicenseText "$(LicenseHeader)" "$(NextButton)"
  LicenseData "$(MitText)"
PageExEnd
PageEx license
  LicenseText "$(PrivacyHeader)" "$(NextButton)"
  LicenseData "$(PrivacyText)"
PageExEnd
Page components
Page directory
Page instfiles

!ifndef IMPORT_UNINST
  UninstPage uninstConfirm
  UninstPage components
  UninstPage instfiles
!endif

!ifdef EXPORT_UNINST
  !uninstfinalize 'copy /Y "%1" "${EXPORT_UNINST}"'
!endif

; --- install -----------------------------------------------------------------------------------------------------------------------
Function .onVerifyInstDir
  ; The folder is owned by the program: only a folder named ReTasked (or empty) is accepted, never e.g. Documents or a drive root.
  StrCpy $0 "$INSTDIR" "" -8
  ${If} $0 != "\ReTasked"
    ${AndIf} ${FileExists} "$INSTDIR\*.*"
    Abort
  ${EndIf}
FunctionEnd

Section "$(SecMain)" SecMain
  SectionIn RO
  SetOutPath "$INSTDIR"

  ; A running copy holds its files open: ask the user to close it (Retry), never kill it. Silent mode: fail with a message.
  lockcheck:
  ClearErrors
  IfFileExists "$INSTDIR\ReTasked.exe" 0 unlocked
  FileOpen $0 "$INSTDIR\ReTasked.exe" a
  IfErrors locked
  FileClose $0
  Goto unlocked
  locked:
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(CloseRunning)" /SD IDCANCEL IDRETRY lockcheck
  Abort "$(CloseRunning)"
  unlocked:

  ; An earlier install of ours (it left Uninstall.exe): remove its program files first, so no stale file of an older version stays.
  ${If} ${FileExists} "$INSTDIR\Uninstall.exe"
    Delete "$INSTDIR\*.dll"
    Delete "$INSTDIR\*.json"
    Delete "$INSTDIR\*.pdb"
  ${EndIf}

  !include "${FILES_INSTALL}"

!ifdef IMPORT_UNINST
  File "/oname=Uninstall.exe" "${IMPORT_UNINST}"
!else
  WriteUninstaller "$INSTDIR\Uninstall.exe"
!endif

  WriteRegStr HKCU "${APPKEY}" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "${APPKEY}" "Version" "${VERSION}"

  WriteRegStr HKCU "${UNKEY}" "DisplayName" "ReTasked"
  WriteRegStr HKCU "${UNKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNKEY}" "Publisher" "ReTasked contributors"
  WriteRegStr HKCU "${UNKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNKEY}" "DisplayIcon" "$INSTDIR\ReTasked.exe,0"
  WriteRegStr HKCU "${UNKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegStr HKCU "${UNKEY}" "URLInfoAbout" "https://github.com/golab5234/ReTasked"
  WriteRegDWORD HKCU "${UNKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNKEY}" "NoRepair" 1
  WriteRegDWORD HKCU "${UNKEY}" "EstimatedSize" 110000
SectionEnd

Section "$(SecShortcut)" SecShortcut
  SetOutPath "$INSTDIR"
  CreateShortCut "$SMPROGRAMS\${LNKNAME}" "$INSTDIR\ReTasked.exe" "" "$INSTDIR\ReTasked.exe" 0
SectionEnd

Section "$(SecAssoc)" SecAssoc
  ; Own extension and ProgID; .rec is only offered under "Open with" (OpenWithProgids). Windows 11 never lets an app take over
  ; an existing default, and we never write a UserChoice.
  WriteRegStr HKCU "Software\Classes\${PROGID}" "" "ReTasked macro"
  WriteRegStr HKCU "Software\Classes\${PROGID}\DefaultIcon" "" "$INSTDIR\ReTasked.exe,0"
  WriteRegStr HKCU "Software\Classes\${PROGID}\shell\open\command" "" '"$INSTDIR\ReTasked.exe" "%1"'
  WriteRegStr HKCU "Software\Classes\${EXT}" "" "${PROGID}"
  WriteRegStr HKCU "Software\Classes\${EXT}\OpenWithProgids" "${PROGID}" ""
  WriteRegStr HKCU "Software\Classes\.rec\OpenWithProgids" "${PROGID}" ""
SectionEnd

Section "$(SecUpdates)" SecUpdates
  ; Marker only; the final hidden section writes the choice either way.
SectionEnd

Section "-Finish"
  ; The update-check choice (PRIVACY): 1 = check GitHub Releases at most once a day, 0 = never. The program reads it at first run.
  SectionGetFlags ${SecUpdates} $0
  IntOp $0 $0 & ${SF_SELECTED}
  ${If} $0 = 0
    WriteRegDWORD HKCU "${APPKEY}" "UpdateCheck" 0
  ${Else}
    WriteRegDWORD HKCU "${APPKEY}" "UpdateCheck" 1
  ${EndIf}
SectionEnd


; --- uninstall ---------------------------------------------------------------------------------------------------------------------
; Removes only what the installer created: the listed files, our registry keys and our shortcut. Never another app's .rec default,
; never the user's recordings (Documents). Settings, drafts and logs go only when the user ticks the second section.
!ifndef IMPORT_UNINST
Section "un.$(SecUnMain)" UnMain
  SectionIn RO

  unlockcheck:
  ClearErrors
  IfFileExists "$INSTDIR\ReTasked.exe" 0 unlocked
  FileOpen $0 "$INSTDIR\ReTasked.exe" a
  IfErrors locked
  FileClose $0
  Goto unlocked
  locked:
  MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(CloseRunning)" /SD IDCANCEL IDRETRY unlockcheck
  Abort "$(CloseRunning)"
  unlocked:

  !include "${FILES_UNINSTALL}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  Delete "$SMPROGRAMS\${LNKNAME}"

  ; Our extension: delete the key only when it still points at our ProgID; the .rec key only loses our value.
  ReadRegStr $0 HKCU "Software\Classes\${EXT}" ""
  ${If} $0 == "${PROGID}"
    DeleteRegKey HKCU "Software\Classes\${EXT}"
  ${Else}
    DeleteRegValue HKCU "Software\Classes\${EXT}\OpenWithProgids" "${PROGID}"
  ${EndIf}
  DeleteRegValue HKCU "Software\Classes\.rec\OpenWithProgids" "${PROGID}"
  DeleteRegKey HKCU "Software\Classes\${PROGID}"
  DeleteRegKey HKCU "${UNKEY}"
  DeleteRegKey HKCU "${APPKEY}"
SectionEnd

Section /o "un.$(SecUnData)" UnData
  RMDir /r "${DATADIR}"
SectionEnd
!endif
