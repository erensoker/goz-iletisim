@echo off
chcp 65001 >nul
setlocal
title Goz Iletisim kurulumu
set "KAYNAK=%~dp0GozIletisim"
set "HEDEF=%LOCALAPPDATA%\GozIletisim"

if not exist "%KAYNAK%\GozIletisim.exe" (
  echo HATA: GozIletisim klasoru bulunamadi.
  echo Zip dosyasini once bir klasore cikartin, sonra Kur.bat'i oradan calistirin.
  pause
  exit /b 1
)

rem .NET Framework 4.7.2 veya ustu var mi? (Windows 10 ile gelir)
set "NETOK="
for /f "tokens=3" %%R in ('reg query "HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" /v Release 2^>nul ^| find "Release"') do set /a NETREL=%%R
if defined NETREL if %NETREL% GEQ 461808 set "NETOK=1"
if not defined NETOK (
  echo UYARI: Bu bilgisayarda .NET Framework 4.7.2 veya ustu bulunamadi.
  echo Windows Update ile guncelleyin ya da Microsoft'un sitesinden .NET Framework 4.8 kurun.
  echo Kuruluma yine de devam ediliyor.
  echo.
)

rem WhatsApp ve YouTube ekranlari icin Microsoft Edge WebView2 gerekir (cogu Windows 10/11'de zaten var)
set "WV2="
for %%K in ("HKLM\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" "HKLM\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" "HKCU\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}") do (
  reg query %%K /v pv >nul 2>&1 && set "WV2=1"
)
if not defined WV2 (
  echo UYARI: Microsoft Edge WebView2 bulunamadi. WhatsApp ve YouTube ekranlari onsuz acilmaz.
  echo Programin geri kalani calisir.
  choice /c EH /m "WebView2 indirme sayfasi acilsin mi? (E=Evet, H=Hayir)"
  if not errorlevel 2 start "" "https://developer.microsoft.com/microsoft-edge/webview2/"
  echo.
)

echo Kuruluyor: %HEDEF%
if not exist "%HEDEF%" mkdir "%HEDEF%"

rem Programi ve ekranlari guncelle; kisisel dosyalari (ayarlar, ogrenilen kelimeler, kayitli cumleler) koru
robocopy "%KAYNAK%" "%HEDEF%" /E /XF settings.json ogrenilen_kelimeler.json kayitli_cumleler.txt /NFL /NDL /NJH /NJS /NP >nul
for %%F in (settings.json ogrenilen_kelimeler.json kayitli_cumleler.txt) do (
  if not exist "%HEDEF%\%%F" if exist "%KAYNAK%\%%F" copy /y "%KAYNAK%\%%F" "%HEDEF%\" >nul
)

rem Istege bagli: Kur.bat'in yanina konan openai_anahtar.txt programa aktarilir.
rem Program ilk acilista anahtari bu bilgisayarda sifreler ve duz dosyayi siler.
if exist "%~dp0openai_anahtar.txt" (
  copy /y "%~dp0openai_anahtar.txt" "%HEDEF%\openai_anahtar.txt" >nul
  echo OpenAI anahtari eklendi. Program ilk acilista sifreleyip saklayacak.
)

rem Internetten indirilen dosyalarin engelini kaldir (yoksa Windows her acilista uyari verebilir)
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%HEDEF%' -Recurse | Unblock-File" >nul 2>&1

rem Masaustu ve Baslat menusu kisayolu
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$w=New-Object -ComObject WScript.Shell; foreach($d in @([Environment]::GetFolderPath('Desktop'),[Environment]::GetFolderPath('Programs'))){ $s=$w.CreateShortcut((Join-Path $d 'Goz Iletisim.lnk')); $s.TargetPath='%HEDEF%\GozIletisim.exe'; $s.WorkingDirectory='%HEDEF%'; $s.IconLocation='%HEDEF%\GozIletisim.exe,0'; $s.Save() }"

echo.
choice /c EH /m "Bilgisayar acilinca program otomatik baslasin mi? (E=Evet, H=Hayir)"
if errorlevel 2 (
  del "%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\Goz Iletisim.lnk" >nul 2>&1
) else (
  powershell -NoProfile -ExecutionPolicy Bypass -Command ^
    "$w=New-Object -ComObject WScript.Shell; $s=$w.CreateShortcut([Environment]::GetFolderPath('Startup')+'\Goz Iletisim.lnk'); $s.TargetPath='%HEDEF%\GozIletisim.exe'; $s.WorkingDirectory='%HEDEF%'; $s.Save()"
)

echo.
echo Kurulum tamam. Masaustundeki "Goz Iletisim" kisayolu ile acabilirsiniz.
echo Programdan cikmak icin klavyede Esc tusuna basin.
echo.
choice /c EH /m "Simdi acilsin mi?"
if errorlevel 2 exit /b 0
start "" "%HEDEF%\GozIletisim.exe"
