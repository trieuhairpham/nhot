; makensis -DAPP=<published folder> -DOUT=<file> [-DSMALL] nhot.nsi
; SMALL: the folder was published without .NET, so the installer sees to it that the computer has it.
Unicode true
Target amd64-unicode
SetCompressor /SOLID lzma
!include MUI2.nsh
!include x64.nsh
!include FileFunc.nsh
!include Sections.nsh
Name "nhot"
OutFile "${OUT}"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\nhot"
!ifndef VER
  !define VER "1.0.0"
!endif
VIProductVersion "${VER}.0"
VIAddVersionKey /LANG=1066 ProductName "nhot"
VIAddVersionKey /LANG=1066 FileDescription "Cài đặt nhot"
VIAddVersionKey /LANG=1066 FileVersion "${VER}"
VIAddVersionKey /LANG=1066 LegalCopyright "threads.com/@phamtrieuhai_"
!define MUI_ICON "..\src\nhot\Assets\nhot.ico"
!define MUI_UNICON "..\src\nhot\Assets\nhot.ico"
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\nhot"
!define RUN "Software\Microsoft\Windows\CurrentVersion\Run"
!define MUI_COMPONENTSPAGE_NODESC
!define MUI_FINISHPAGE_TITLE "Đã cài xong nhot"
!define MUI_FINISHPAGE_TEXT "nhot nằm trên taskbar, cạnh đồng hồ.$\r$\nBấm biểu tượng nhot ở khay hệ thống (mũi tên ^) để mở bảng điều khiển."
!define MUI_FINISHPAGE_RUN "$INSTDIR\nhot.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Mở nhot ngay"
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Vietnamese"

!ifdef SMALL
; $1: the .NET 10 Desktop Runtime found on this computer, or nothing.
Function FindDotNet
  FindFirst $0 $1 "$PROGRAMFILES64\dotnet\shared\Microsoft.WindowsDesktop.App\10.*"
  FindClose $0
  ${If} $1 != ""
    Return
  ${EndIf}
  ; Installed in another folder: its installer notes every version here.
  SetRegView 32
  StrCpy $2 0
  ${Do}
    EnumRegValue $3 HKLM "SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App" $2
    ${If} $3 == ""
      ${ExitDo}
    ${EndIf}
    StrCpy $4 $3 3
    ${If} $4 == "10."
      StrCpy $1 $3
      ${ExitDo}
    ${EndIf}
    IntOp $2 $2 + 1
  ${Loop}
  SetRegView lastused
FunctionEnd

; Before anything is installed. A computer that has it is not asked.
Function NeedDotNet
  Call FindDotNet
  ${If} $1 != ""
    Return
  ${EndIf}
  MessageBox MB_OKCANCEL|MB_ICONINFORMATION "Máy này chưa có .NET 10 Desktop Runtime của Microsoft (miễn phí, chỉ cài một lần).$\r$\n$\r$\nBấm OK để tải về, rồi mở file vừa tải và cài nó." /SD IDCANCEL IDOK +2
    Abort
  ExecShell "open" "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe"
  ${Do}
    MessageBox MB_RETRYCANCEL|MB_ICONINFORMATION "Cài .NET xong thì bấm Thử lại (Retry) để cài tiếp nhot." /SD IDCANCEL IDRETRY +2
      Abort
    Call FindDotNet
  ${LoopUntil} $1 != ""
FunctionEnd
!endif

!macro CLOSE
  nsExec::Exec 'taskkill /IM nhot.exe /F'
  Pop $0
  Sleep 600
!macroend

; Until 1.1 it was called Nhots. That one goes, and its songs and settings move over.
Function FormerName
  nsExec::Exec 'taskkill /IM Nhots.exe /F'
  Pop $0
  ${If} ${FileExists} "$LOCALAPPDATA\Programs\Nhots\Nhots.exe"
    Sleep 600
    RMDir /r "$LOCALAPPDATA\Programs\Nhots"
    Delete "$SMPROGRAMS\Nhots.lnk"
    Delete "$DESKTOP\Nhots.lnk"
    DeleteRegValue HKCU "${RUN}" "Nhots"
    DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\Nhots"
  ${EndIf}
  ${If} ${FileExists} "$LOCALAPPDATA\Nhots\*.*"
  ${AndIfNot} ${FileExists} "$LOCALAPPDATA\nhot\*.*"
    Rename "$LOCALAPPDATA\Nhots" "$LOCALAPPDATA\nhot"
  ${EndIf}
FunctionEnd

Section "nhot"
  SectionIn RO
  !insertmacro CLOSE
  Call FormerName
  ; An older version's files go first. Only ever this folder, and only when it is nhot'.
  ${If} ${FileExists} "$INSTDIR\nhot.exe"
    RMDir /r "$INSTDIR"
  ${EndIf}
  SetOutPath "$INSTDIR"
  File /r "${APP}\*.*"
  WriteUninstaller "$INSTDIR\uninstall.exe"
  ; Deleted first: written over, they would keep the capital they had until 0.4.
  Delete "$SMPROGRAMS\nhot.lnk"
  CreateShortcut "$SMPROGRAMS\nhot.lnk" "$INSTDIR\nhot.exe"
  WriteRegStr HKCU "${KEY}" "DisplayName" "nhot"
  WriteRegStr HKCU "${KEY}" "DisplayVersion" "${VER}"
  WriteRegStr HKCU "${KEY}" "DisplayIcon" "$INSTDIR\nhot.exe"
  WriteRegStr HKCU "${KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegDWORD HKCU "${KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${KEY}" "NoRepair" 1
  ${If} ${FileExists} "$DESKTOP\nhot.lnk"
    Delete "$DESKTOP\nhot.lnk"
    CreateShortcut "$DESKTOP\nhot.lnk" "$INSTDIR\nhot.exe"
  ${EndIf}
  ; Icons are remembered: this has Windows look at them again.
  System::Call 'shell32::SHChangeNotify(i 0x08000000, i 0, p 0, p 0)'
SectionEnd
Section "Mở cùng Windows" SecRun
  DeleteRegValue HKCU "${RUN}" "nhot"
  WriteRegStr HKCU "${RUN}" "nhot" '"$INSTDIR\nhot.exe"'
SectionEnd
Section /o "Lối tắt ngoài màn hình nền" SecDesk
  CreateShortcut "$DESKTOP\nhot.lnk" "$INSTDIR\nhot.exe"
SectionEnd

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP "nhot cần Windows 10 hoặc 11 bản 64-bit." /SD IDOK
    Abort
  ${EndIf}
  ; Installed before: what was chosen then stays.
  ${If} ${FileExists} "$INSTDIR\nhot.exe"
    ReadRegStr $0 HKCU "${RUN}" "nhot"
    ${If} $0 == ""
      !insertmacro UnselectSection ${SecRun}
    ${EndIf}
  ${ElseIf} ${FileExists} "$LOCALAPPDATA\Programs\Nhots\Nhots.exe"
    ReadRegStr $0 HKCU "${RUN}" "Nhots"
    ${If} $0 == ""
      !insertmacro UnselectSection ${SecRun}
    ${EndIf}
    ${If} ${FileExists} "$DESKTOP\Nhots.lnk"
      !insertmacro SelectSection ${SecDesk}
    ${EndIf}
  ${EndIf}
  !ifdef SMALL
    Call NeedDotNet
  !endif
FunctionEnd

; The app updates itself by running this silently, and comes back by itself.
Function .onInstSuccess
  ${If} ${Silent}
    ${GetParameters} $0
    ClearErrors
    ${GetOptions} $0 "/UPDATE" $1
    ${IfNot} ${Errors}
      Exec '"$INSTDIR\nhot.exe"'
    ${EndIf}
  ${EndIf}
FunctionEnd

Section "Uninstall"
  !insertmacro CLOSE
  Delete "$SMPROGRAMS\nhot.lnk"
  Delete "$DESKTOP\nhot.lnk"
  ; the pop-ups of other apps that nhot had turned off come back
  banner:
    EnumRegValue $1 HKCU "Software\nhot\Banners" 0
    StrCmp $1 "" banners_done
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\$1" "ShowBanner"
    DeleteRegValue HKCU "Software\nhot\Banners" $1
    Goto banner
  banners_done:
  DeleteRegKey HKCU "Software\nhot\Banners"
  DeleteRegValue HKCU "${RUN}" "nhot"
  DeleteRegKey HKCU "${KEY}"
  ${If} ${FileExists} "$INSTDIR\nhot.exe"
    RMDir /r "$INSTDIR"
  ${EndIf}
  MessageBox MB_YESNO|MB_DEFBUTTON2 "Xóa luôn playlist, bài đã thích và lịch sử nghe?" /SD IDNO IDNO keep
  RMDir /r "$LOCALAPPDATA\nhot"
  keep:
SectionEnd
