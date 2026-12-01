@echo off
setlocal
call "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1

if not exist "%~dp0out" mkdir "%~dp0out"

cl.exe /nologo /LD /O2 /MD /EHsc /std:c++17 /W3 ^
  /I"%~dp0third_party\reshade\include" ^
  "%~dp0HelestheticStudioBridge.cpp" ^
  /Fe:"%~dp0out\HelestheticStudioBridge.addon64" ^
  /Fo:"%~dp0out\HelestheticStudioBridge.obj" ^
  /link /IMPLIB:"%~dp0out\HelestheticStudioBridge.lib"
if errorlevel 1 exit /b 1

echo.
echo Built successfully: %~dp0out\HelestheticStudioBridge.addon64
