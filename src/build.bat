@echo off
rem Builds pendrive\TextToSQL\TextToSQL.exe with the C# compiler that ships with Windows.
rem Optional first argument: another output name (for example TextToSQL_test.exe).
set OUT=%~1
if "%OUT%"=="" set OUT=TextToSQL.exe
if not exist "%~dp0app.ico" powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make_icon.ps1"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize /target:winexe /platform:x64 /win32icon:"%~dp0app.ico" /out:"%~dp0..\pendrive\TextToSQL\%OUT%" /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /codepage:65001 "%~dp0TextToSQL.cs"
