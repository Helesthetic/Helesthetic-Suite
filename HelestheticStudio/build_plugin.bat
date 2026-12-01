@echo off
setlocal
"C:\Users\binan\.dotnet\dotnet.exe" build "%~dp0HelestheticStudio.csproj" -c Release -o "%~dp0out"
if errorlevel 1 exit /b 1
echo.
echo Built successfully: %~dp0out\HelestheticStudio.dll
