@echo off
setlocal
for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vs=%%i"
if not defined vs exit /b 2
call "%vs%\VC\Auxiliary\Build\vcvars64.bat" || exit /b 1
if not exist Library\StartupPlayer mkdir Library\StartupPlayer
pushd Library\StartupPlayer || exit /b 1
echo LIBRARY UnityPlayer.dll>Player.def
echo EXPORTS>>Player.def
echo UnityMain2>>Player.def
lib /nologo /def:Player.def /machine:x64 /out:Player.lib || exit /b 1
cl /nologo /O2 /MT /I"%~1" "%~dp0Startup.cpp" Player.lib user32.lib dwmapi.lib /link /subsystem:windows /manifest:no || exit /b 1
cl /nologo /O2 /MT "%~dp0Resources.cpp" || exit /b 1
Resources.exe "%~2" Startup.exe || exit /b 1
copy /y Startup.exe "%~2" >nul || exit /b 1
popd
