@echo off
chcp 65001 >nul
title Goz Iletisim kaldirma
set "HEDEF=%LOCALAPPDATA%\GozIletisim"
echo Bu islem programi, ayarlari, ogrenilen kelimeleri, kayitli cumleleri ve notlari siler.
choice /c EH /m "Devam edilsin mi?"
if errorlevel 2 exit /b 0
taskkill /im GozIletisim.exe /f >nul 2>&1
powershell -NoProfile -Command "foreach($d in @([Environment]::GetFolderPath('Desktop'),[Environment]::GetFolderPath('Programs'),[Environment]::GetFolderPath('Startup'))){ Remove-Item -LiteralPath (Join-Path $d 'Goz Iletisim.lnk') -ErrorAction SilentlyContinue }"
rmdir /s /q "%HEDEF%"
echo Kaldirildi.
pause
