; RDP Whitelist installer (Inno Setup 6.3 or later). Built by build.cmd.
#define FullVersion GetVersionNumbersString("dist\RdpWhitelist.exe")
#define AppVersion Copy(FullVersion, 1, RPos(".", FullVersion) - 1)

[Setup]
; Must never change: upgrades and uninstalling depend on it.
AppId={{7C0B6E52-3B0E-4F0C-9C57-52D0E1B6A9F4}
AppName=RDP Whitelist
AppVersion={#AppVersion}
AppPublisherURL=https://github.com/emil01001101/RdpWhitelist
VersionInfoVersion={#FullVersion}
DefaultDirName={commonpf64}\RdpWhitelist
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir=dist
SetupIconFile=assets\app.ico
OutputBaseFilename=RdpWhitelist-Setup
UninstallDisplayIcon={app}\RdpWhitelist.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "dist\RdpWhitelist.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\RDP Whitelist"; Filename: "{app}\RdpWhitelist.exe"

[Registry]
; The tray icon starts when any user signs in.
Root: HKLM; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "RdpWhitelistTray"; ValueData: """{app}\RdpWhitelist.exe"" --tray"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\RdpWhitelist.exe"; Parameters: "--tray"; Flags: nowait runasoriginaluser
Filename: "{app}\RdpWhitelist.exe"; Parameters: "--manage"; Description: "Open the whitelist"; Flags: postinstall unchecked nowait skipifsilent runascurrentuser

[UninstallDelete]
Type: files; Name: "{app}\whitelist.txt"
Type: files; Name: "{app}\service.log"
Type: files; Name: "{app}\status.txt"
Type: files; Name: "{app}\country-*.txt"
Type: files; Name: "{app}\service.log.old"

[Code]
var
  ListPage: TWizardPage;
  ListMemo: TNewMemo;
  Spain, Romania: TNewCheckBox;

function GetSystemMetrics(Index: Integer): Integer;
  external 'GetSystemMetrics@user32.dll stdcall';

function RunTool(const Exe, Params: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(Exe, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function ListFile: String;
begin
  Result := ExpandConstant('{tmp}\whitelist.txt');
end;

function AddCountry(const Caption: String; Left: Integer): TNewCheckBox;
begin
  Result := TNewCheckBox.Create(ListPage);
  Result.Parent := ListPage.Surface;
  Result.Caption := Caption;
  Result.Left := Left;
  Result.Width := ListPage.SurfaceWidth div 2;
  Result.Top := ListPage.SurfaceHeight - Result.Height;
end;

function SaveList: Boolean;
var
  Lines: TArrayOfString;
  I: Integer;
begin
  SetArrayLength(Lines, ListMemo.Lines.Count);
  for I := 0 to ListMemo.Lines.Count - 1 do
    Lines[I] := ListMemo.Lines[I];
  if Spain.Checked then
  begin
    SetArrayLength(Lines, GetArrayLength(Lines) + 1);
    Lines[GetArrayLength(Lines) - 1] := 'Country:ES # Spain';
  end;
  if Romania.Checked then
  begin
    SetArrayLength(Lines, GetArrayLength(Lines) + 1);
    Lines[GetArrayLength(Lines) - 1] := 'Country:RO # Romania';
  end;
  Result := SaveStringsToUTF8File(ListFile, Lines, False);
end;

procedure InitializeWizard;
var
  Lines: TArrayOfString;
  I: Integer;
begin
  ListPage := CreateCustomPage(wpWelcome, 'Allowed addresses',
    'Remote Desktop will answer only these. One per line: IP address, network, DNS name or LocalSubnet.');
  ListMemo := TNewMemo.Create(ListPage);
  ListMemo.Parent := ListPage.Surface;
  ListMemo.Width := ListPage.SurfaceWidth;
  Spain := AddCountry('Allow any address from Spain', 0);
  Romania := AddCountry('Allow any address from Romania', ListPage.SurfaceWidth div 2);
  ListMemo.Height := Spain.Top - ScaleY(8);
  ListMemo.ScrollBars := ssVertical;
  ExtractTemporaryFile('RdpWhitelist.exe');
  // On upgrade, start from the list that is already installed.
  if RunTool(ExpandConstant('{tmp}\RdpWhitelist.exe'), '--export "' + ListFile + '"')
     and LoadStringsFromFile(ListFile, Lines) then
    for I := 0 to GetArrayLength(Lines) - 1 do
      if Pos('COUNTRY:ES', Uppercase(Trim(Lines[I]))) = 1 then
        Spain.Checked := True
      else if Pos('COUNTRY:RO', Uppercase(Trim(Lines[I]))) = 1 then
        Romania.Checked := True
      else
        ListMemo.Lines.Add(Lines[I]);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID <> ListPage.ID then
    Exit;
  if not SaveList or not RunTool(ExpandConstant('{tmp}\RdpWhitelist.exe'), '--check "' + ListFile + '"') then
  begin
    SuppressibleMsgBox('The list is empty or contains an invalid address.', mbError, MB_OK, IDOK);
    Result := False;
    Exit;
  end;
  if GetSystemMetrics($1000) <> 0 then
    Result := SuppressibleMsgBox('You are connected through RDP. If your address is not on the list, you will lose the connection. Continue?',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
begin
  Result := '';
  Exe := ExpandConstant('{app}\RdpWhitelist.exe');
  if FileExists(Exe) and not RunTool(ExpandConstant('{tmp}\RdpWhitelist.exe'), '--stop') then
    Result := 'The existing service could not be stopped.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    if not SaveList or not RunTool(ExpandConstant('{app}\RdpWhitelist.exe'), '--install "' + ListFile + '"') then
      SuppressibleMsgBox('The files were copied, but the service did NOT start and RDP may be unprotected. See '
        + ExpandConstant('{app}\service.log'), mbCriticalError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    if not RunTool(ExpandConstant('{app}\RdpWhitelist.exe'), '--uninstall') then
      RaiseException('The service or its filters could not be removed. Uninstalling was stopped.');
end;
