@echo off
rem Runs the watchdog's commands from a terminal:
rem   watchdog [ui|start|stop|restart|status|check|install|uninstall|log]
rem A terminal doesn't wait for a windowed program to finish, but a batch file does.
if "%~1"=="" (start "" "%~dp0AppleMusicWatchdog.exe") else if /i "%~1"=="ui" (start "" "%~dp0AppleMusicWatchdog.exe" %*) else "%~dp0AppleMusicWatchdog.exe" %*
