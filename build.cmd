@echo off
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF
"%CSC%" /nologo /target:winexe /optimize+ /utf8output ^
  /win32icon:"%~dp0MacherllPanel.ico" ^
  /resource:"%~dp0MacherllPanel.ico",MacherllPanel.ico ^
  /out:"%~dp0MacherllPanel.exe" ^
  /r:"%WPF%\PresentationFramework.dll" ^
  /r:"%WPF%\PresentationCore.dll" ^
  /r:"%WPF%\WindowsBase.dll" ^
  /r:System.Xaml.dll ^
  /r:System.Windows.Forms.dll ^
  "%~dp0MacherllPanel.cs"
if %errorlevel% equ 0 echo Build succeeded: MacherllPanel.exe
