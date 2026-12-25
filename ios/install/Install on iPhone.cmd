@echo off
title Gloop for iPhone
wsl.exe -d Ubuntu-24.04 -u phone --cd "%~dp0." -- bash /usr/local/bin/glassdesktop-install
echo.
pause
