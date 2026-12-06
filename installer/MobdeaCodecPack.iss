; ============================================================================
;  Mobdea Codec Pack — Inno Setup 6 installer
;  Build with: scripts\build.ps1  (passes /DMyAppVersion=x.y.z)
; ============================================================================

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#define MyAppName "مبدع — Mobdea Codec Pack"
#define MyAppPublisher "Mobdea Labs"
#define MyAppURL "https://github.com/mobdea/mobdea-codec-pack"
#define MyAppExeName "Mobdea.exe"
#define MyProgId "Mobdea.Player"
#define MyUninstallKey "MobdeaCodecPack"

[Setup]
AppId={{8C2D1E20-9F51-4A62-9C5D-31DE8B2D6F11}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} Setup
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
DefaultDirName={autopf}\Mobdea Codec Pack
DefaultGroupName=Mobdea Codec Pack
DisableProgramGroupPage=yes
LicenseFile=..\THIRD-PARTY-NOTICES.md
OutputDir=..\artifacts\dist
OutputBaseFilename=Mobdea_Codec_Pack_Setup
SetupIconFile=..\assets\icons\mobdea.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=no
LZMAUseSeparateProcess=yes
LZMANumBlockThreads=2
WizardStyle=modern
WizardSizePercent=110
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
MinVersion=10.0.17763
CloseApplications=yes
RestartApplications=no
RestartIfNeededByRun=no
SetupLogging=yes
UsePreviousAppDir=yes
UsePreviousLanguage=no
ShowLanguageDialog=auto
AppMutex=Local\Mobdea.CodecPack.Singleton
ChangesAssociations=no
DisableWelcomePage=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[CustomMessages]
english.RuntimeMissing=Microsoft .NET 8 Desktop Runtime is required. Install it, then run this setup again.
arabic.RuntimeMissing=يتطلب مبدع .NET 8 Desktop Runtime. ثبّته ثم أعد تشغيل المثبّت.
english.RegisterCodecs=Registering DirectShow codecs…
arabic.RegisterCodecs=جارٍ تسجيل ترميز DirectShow…

[Files]
Source: "..\artifacts\publish\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\installer\prereqs\windowsdesktop-runtime-8.0-win-x64.exe"; Flags: dontcopy skipifsourcedoesntexist
Source: "..\installer\manifest\manifest_public_key.pem"; DestDir: "{app}\Manifest"; Flags: skipifsourcedoesntexist
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}\licenses"; Flags: ignoreversion isreadme

[Icons]
Name: "{group}\Mobdea Codec Pack"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{group}\Mobdea Player"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--page Player"; WorkingDir: "{app}"
Name: "{group}\Codec Diagnostics"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--page Tools"; WorkingDir: "{app}"
Name: "{group}\{cm:UninstallProgram,Mobdea Codec Pack}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Mobdea Codec Pack"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; WorkingDir: "{app}"

; File associations and run-at-login are per-user choices made inside the app,
; not in this elevated install context.

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,Mobdea Codec Pack}"; \
  Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--uninstall-associations"; Flags: runhidden waituntilterminated; RunOnceId: "MobdeaAssoc"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\payload"
Type: files; Name: "{app}\Manifest\codecs_manifest.json"
Type: dirifempty; Name: "{app}\Manifest"

[Code]
var
  RuntimeInstalled: Boolean;

function DotNetDesktopRuntime8Present(): Boolean;
var
  FindRec: TFindRec;
  BaseDir: String;
begin
  Result := False;
  BaseDir := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App');
  if FindFirst(BaseDir + '\8.*', FindRec) then
  begin
    repeat
      if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
      begin
        Result := True;
        Break;
      end;
    until not FindNext(FindRec);
    FindClose(FindRec);
  end;
end;

function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
  Prereq: String;
begin
  RuntimeInstalled := DotNetDesktopRuntime8Present();
  if RuntimeInstalled then
  begin
    Result := True;
    Exit;
  end;

  Prereq := ExpandConstant('{tmp}\windowsdesktop-runtime-8.0-win-x64.exe');
  try
    ExtractTemporaryFile('windowsdesktop-runtime-8.0-win-x64.exe');
  except
    // The prerequisite is optional in source builds; initialization falls through.
  end;
  if FileExists(Prereq) then
  begin
    if WizardSilent then
      Exec(Prereq, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
    else
      Exec(Prereq, '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, ResultCode);

    RuntimeInstalled := DotNetDesktopRuntime8Present();
    if RuntimeInstalled then
    begin
      Result := True;
      Exit;
    end;
  end;

  MsgBox(CustomMessage('RuntimeMissing') + #13#10 + #13#10 +
         'https://dotnet.microsoft.com/download/dotnet/8.0', mbCriticalError, MB_OK);
  Result := False;
end;

procedure RegisterFilter(FilterPath: String);
var
  ResultCode: Integer;
begin
  if FileExists(FilterPath) then
    Exec(ExpandConstant('{sys}\regsvr32.exe'), '/s "' + FilterPath + '"', '',
         SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure RegisterFilter32(FilterPath: String);
var
  ResultCode: Integer;
begin
  if FileExists(FilterPath) then
    Exec(ExpandConstant('{syswow64}\regsvr32.exe'), '/s "' + FilterPath + '"', '',
         SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure UnregisterFilter(FilterPath: String);
var
  ResultCode: Integer;
begin
  if FileExists(FilterPath) then
    Exec(ExpandConstant('{sys}\regsvr32.exe'), '/u /s "' + FilterPath + '"', '',
         SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure UnregisterFilter32(FilterPath: String);
var
  ResultCode: Integer;
begin
  if FileExists(FilterPath) then
    Exec(ExpandConstant('{syswow64}\regsvr32.exe'), '/u /s "' + FilterPath + '"', '',
         SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

procedure RegisterBundledCodecs();
var
  BaseDir: String;
begin
  BaseDir := ExpandConstant('{app}\Codecs\x64\');
  RegisterFilter(BaseDir + 'LAVSplitter.ax');
  RegisterFilter(BaseDir + 'LAVVideo.ax');
  RegisterFilter(BaseDir + 'LAVAudio.ax');
  RegisterFilter(BaseDir + 'MpcVideoRenderer64.ax');
  RegisterFilter(BaseDir + 'VSFilter.dll');
  RegisterFilter(BaseDir + 'XySubFilter.dll');
  RegisterFilter(ExpandConstant('{app}\Codecs\madVR\madVR64.ax'));
  RegisterFilter32(ExpandConstant('{app}\Codecs\madVR\madVR.ax'));
  RegisterFilter(ExpandConstant('{app}\Codecs\Thumbnails\IcarosThumbnailProvider.dll'));
  RegisterFilter(ExpandConstant('{app}\Codecs\Thumbnails\IcarosPropertyHandler.dll'));
end;

procedure UnregisterBundledCodecs();
var
  BaseDir: String;
begin
  BaseDir := ExpandConstant('{app}\Codecs\x64\');
  UnregisterFilter(BaseDir + 'LAVSplitter.ax');
  UnregisterFilter(BaseDir + 'LAVVideo.ax');
  UnregisterFilter(BaseDir + 'LAVAudio.ax');
  UnregisterFilter(BaseDir + 'MpcVideoRenderer64.ax');
  UnregisterFilter(BaseDir + 'VSFilter.dll');
  UnregisterFilter(BaseDir + 'XySubFilter.dll');
  UnregisterFilter(ExpandConstant('{app}\Codecs\madVR\madVR64.ax'));
  UnregisterFilter32(ExpandConstant('{app}\Codecs\madVR\madVR.ax'));
  UnregisterFilter(ExpandConstant('{app}\Codecs\Thumbnails\IcarosThumbnailProvider.dll'));
  UnregisterFilter(ExpandConstant('{app}\Codecs\Thumbnails\IcarosPropertyHandler.dll'));
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if not WizardSilent then
      WizardForm.StatusLabel.Caption := CustomMessage('RegisterCodecs');
    RegisterBundledCodecs();
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    UnregisterBundledCodecs();
end;
