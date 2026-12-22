@echo off
setlocal
cd /d "%~dp0"
if exist "%~dp0NEXUS-Media-Player-1.2.2.exe" goto launch
echo NEXUS Media Player - compiling on first launch...
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" goto missing
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /reference:System.Web.Extensions.dll /reference:System.Core.dll /reference:System.Security.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /win32icon:"%~dp0source\nexus.ico" /out:"%~dp0NEXUS-Media-Player-1.2.2.exe" "%~dp0source\Player.cs" "%~dp0source\OwnedProcess.cs" "%~dp0source\StreamingBridge.cs" "%~dp0source\TwitchAccount.cs" "%~dp0source\TwitchChat.cs" "%~dp0source\TwitchChatAssets.cs" "%~dp0source\EngineSetup.cs" "%~dp0source\UpdateSetup.cs"
if errorlevel 1 goto failed
:launch
start "" "%~dp0NEXUS-Media-Player-1.2.2.exe"
exit /b 0
:missing
echo .NET Framework compiler is unavailable. Windows 10/11 with .NET Framework 4.8 is required.
pause
exit /b 1
:failed
echo Compilation failed. Check the error above.
pause
exit /b 1
