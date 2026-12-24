#ifndef Stage
  #error Stage is required
#endif
[Setup]
AppId={{FC211354-5FD0-4C8F-8C6D-9DC2F79B39BA}
AppName=ezdrop
AppVersion=0.5.3
AppVerName=ezdrop 0.5.3
DefaultDirName={autopf}\ezdrop
DefaultGroupName=ezdrop
DisableDirPage=yes
DisableProgramGroupPage=yes
AllowNoIcons=yes
DisableWelcomePage=yes
DisableStartupPrompt=yes
DisableReadyPage=yes
DisableFinishedPage=yes
ArchitecturesAllowed=x64compatible and not arm64
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
PrivilegesRequired=admin
AppMutex=Local\ezdrop.Desktop
CloseApplications=no
ChangesAssociations=yes
OutputDir=..\dist
OutputBaseFilename=ezdrop-setup-0.5.3-Windows-x64
WizardStyle=modern
Compression=lzma2/normal
SolidCompression=yes
VersionInfoDescription=ezdrop 离线安装助手
VersionInfoVersion=0.5.3.0

[Messages]
SetupWindowTitle=%1 安装助手
ButtonNext=下一步
ButtonBack=上一步
ButtonInstall=安装
ButtonCancel=取消
ButtonFinish=完成
ButtonYes=是
ButtonNo=否
WizardSelectTasks=安装 ezdrop
SelectTasksDesc=在电脑和 iPhone 之间隔空投送
SelectTasksLabel2=插上 RTL8821CU 网卡，点“一键安装”。如果这块网卡正在上网，请先断开它的 Wi-Fi。也可先安装，ezdrop 会等待插卡。
WizardInstalling=正在安装
InstallingLabel=正在安装 ezdrop 和离线运行组件。
StatusExtractFiles=正在复制文件…
StatusCreateIcons=正在创建快捷方式…
FinishedHeadingLabel=ezdrop 已安装
FinishedLabel=请在桌面或开始菜单中打开“ezdrop”。以后换一块相同型号的网卡，插入后打开 ezdrop 即可配置。
ClickFinish=点击“完成”关闭助手。
ConfirmUninstall=确定移除 %1 吗？如需恢复普通 Wi-Fi，请先插入已配置的那块网卡。
UninstalledAll=已移除 %1。

[Tasks]
Name: "configure"; Description: "将网卡从普通 Wi-Fi 切换为隔空投送，并打开 ezdrop"; Flags: checkedonce
Name: "desktopicon"; Description: "创建桌面快捷方式"; Flags: checkedonce
Name: "contextmenu"; Description: "在文件右键菜单中添加「通过 ezdrop 投送」"

[Files]
Source: "{#Stage}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
; Use the bundled non-elevated .NET host for Explorer. The broker invokes the
; existing setup manager only if no desktop is listening for this user.
Root: HKLM64; Subkey: "Software\Classes\CLSID\{{6C91B9E5-39F3-4D2F-B97A-3EA33C73FBA7}"; ValueType: string; ValueData: "ezdrop 文件投送"; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKLM64; Subkey: "Software\Classes\CLSID\{{6C91B9E5-39F3-4D2F-B97A-3EA33C73FBA7}\LocalServer32"; ValueType: string; ValueData: """{app}\dotnet\dotnet.exe"" ""{app}\ezdrop.dll"" --shell-drop"; Tasks: contextmenu
Root: HKLM64; Subkey: "Software\Classes\*\shell\ezdrop.Share"; ValueType: string; ValueData: "通过 ezdrop 投送"; Tasks: contextmenu; Flags: uninsdeletekey
Root: HKLM64; Subkey: "Software\Classes\*\shell\ezdrop.Share"; ValueType: string; ValueName: "MultiSelectModel"; ValueData: "Player"; Tasks: contextmenu
Root: HKLM64; Subkey: "Software\Classes\*\shell\ezdrop.Share\DropTarget"; ValueType: string; ValueName: "CLSID"; ValueData: "{{6C91B9E5-39F3-4D2F-B97A-3EA33C73FBA7}"; Tasks: contextmenu
; A subsequent install can turn the verb off. Only clean up this install's entries.
Root: HKLM64; Subkey: "Software\Classes\*\shell\ezdrop.Share"; Tasks: not contextmenu; Check: OwnShell; Flags: deletekey
Root: HKLM64; Subkey: "Software\Classes\CLSID\{{6C91B9E5-39F3-4D2F-B97A-3EA33C73FBA7}"; Tasks: not contextmenu; Check: OwnShell; Flags: deletekey

[Icons]
Name: "{group}\ezdrop"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File ""{app}\Manage-ezdrop.ps1"" -Action Open"; Flags: runminimized
Name: "{autodesktop}\ezdrop"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File ""{app}\Manage-ezdrop.ps1"" -Action Open"; Tasks: desktopicon; Flags: runminimized
Name: "{group}\恢复网卡的普通 Wi-Fi"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File ""{app}\Manage-ezdrop.ps1"" -Action Restore"; Flags: runminimized

[Code]
function OwnShell(): Boolean;
var Command: String;
begin
  Result := RegQueryStringValue(HKLM64, 'Software\Classes\CLSID\{6C91B9E5-39F3-4D2F-B97A-3EA33C73FBA7}\LocalServer32', '', Command)
    and (CompareText(Command, ExpandConstant('"{app}\dotnet\dotnet.exe" "{app}\ezdrop.dll" --shell-drop')) = 0);
end;

function RunAssistant(Action: String): Boolean;
var Code: Integer; Options: String;
begin
  Options := ' -Quiet';
  if Action = 'Install' then
    if not WizardSilent then Options := ' -OpenWhenReady';
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\Manage-ezdrop.ps1') + '" -Action ' + Action + Options,
    ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, Code);
  if not Result then begin
    Log('Could not start setup helper. Windows error ' + IntToStr(Code));
    if Action = 'Install' then
      SuppressibleMsgBox('软件已安装。请从桌面或开始菜单打开 ezdrop，继续配置网卡。', mbInformation, MB_OK, IDOK);
  end;
  Result := Result and (Code = 0);
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if (Step = ssPostInstall) and WizardIsTaskSelected('configure') then begin
    WizardForm.StatusLabel.Caption := '正在检查网卡并准备隔空投送…';
    if not RunAssistant('Install') then begin
      Log('Adapter configuration incomplete. See driver-state\setup.log');
      if WizardSilent then RaiseException('Adapter setup incomplete.');
    end;
  end;
end;

procedure CurPageChanged(PageID: Integer);
begin
  if PageID = wpSelectTasks then WizardForm.NextButton.Caption := '一键安装';
end;

function InitializeUninstall(): Boolean;
begin
  Result := RunAssistant('Remove');
  if not Result then SuppressibleMsgBox('网卡恢复或清理未完成。请退出 ezdrop 并检查安装目录中的 driver-state\setup.log 后重试。', mbError, MB_OK, IDOK);
end;
