@echo off
rem Builds pendrive\TextToSQL\TextToSQL Admin.exe: the same engine as TextToSQL.exe (TextToSQL.cs) with the
rem admin-page window (Admin.cs), compiled with the C# compiler that ships with Windows.
if not exist "%~dp0admin.ico" powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0make_admin_icon.ps1"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize /target:winexe /platform:x64 /define:ADMIN /main:AdminProgram /win32icon:"%~dp0admin.ico" /out:"%~dp0..\pendrive\TextToSQL\TextToSQL Admin.exe" /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /codepage:65001 "%~dp0TextToSQL.cs" "%~dp0Admin.cs"
