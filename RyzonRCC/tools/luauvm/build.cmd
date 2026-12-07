@echo off
rem Builds ryzon-luau.dll (Luau 0.712 VM + compiler, server-side script runtime) with the Visual Studio C++ tools.
rem Uses the same Luau sources as tools\luauc (..\..\reference\luau-0.712).
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
for /f "usebackq delims=" %%v in (`call "%VSWHERE%" -latest -prerelease -products * -property installationPath`) do set "VS=%%v"
if not defined VS (echo Visual Studio with C++ tools not found & exit /b 1)
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set "L=%~dp0..\..\reference\luau-0.712"
if not exist "%~dp0obj" mkdir "%~dp0obj"
cl /nologo /O2 /EHsc /std:c++20 /MT /DNDEBUG /LD ^
  "/DLUA_API=extern \"C\" __declspec(dllexport)" "/DLUACODE_API=extern \"C\" __declspec(dllexport)" ^
  /I"%L%\Common\include" /I"%L%\Ast\include" /I"%L%\Compiler\include" /I"%L%\VM\include" /I"%L%\VM\src" ^
  /Fo"%~dp0obj\\" /Fe"%~dp0ryzon-luau.dll" ^
  "%~dp0ryzon-luau.cpp" ^
  "%L%\Common\src\*.cpp" "%L%\Ast\src\*.cpp" "%L%\Compiler\src\*.cpp" "%L%\VM\src\*.cpp" || exit /b 1
echo built %~dp0ryzon-luau.dll
