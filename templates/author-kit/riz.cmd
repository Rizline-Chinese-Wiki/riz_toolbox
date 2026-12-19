@echo off
setlocal
dotnet "%~dp0tools\creator\riz.dll" %*
exit /b %errorlevel%
