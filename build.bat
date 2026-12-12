@echo off
rem Compile WakfuFocus.exe avec le compilateur C# fourni par Windows (.NET Framework 4)
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
cd /d "%~dp0src"
"%CSC%" /nologo /target:winexe /win32icon:WakfuFocus.ico /resource:WakfuFocus.ico,app.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Web.Extensions.dll /out:..\WakfuFocus.exe WakfuFocus.cs
if errorlevel 1 (echo Echec de la compilation & pause & exit /b 1)
echo OK : WakfuFocus.exe cree.
pause
