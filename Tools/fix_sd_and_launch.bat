@echo off
rem ========= SD WebUI LAUNCH ONLY (no fix logic) =========
set PIP_CONSTRAINT=E:\SD\gen_pipeline\pip-constraint.txt
set GIT_TERMINAL_PROMPT=0
cd /d E:\SD\stable-diffusion-webui
call webui-user.bat
pause
