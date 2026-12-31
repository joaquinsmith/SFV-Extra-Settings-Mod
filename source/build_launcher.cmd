@echo off
rem Builds "SFV Extra Settings Mod.exe" with the .NET Framework included in Windows.
cd /d "%~dp0"
"%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /win32icon:icon.ico /resource:..\languages\en.txt,en.txt /lib:"%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\WPF" /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /out:"..\SFV Extra Settings Mod.exe" Launcher.cs Background.cs Languages.cs
if errorlevel 1 pause
