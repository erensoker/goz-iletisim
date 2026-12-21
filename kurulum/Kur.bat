@echo off
chcp 65001 >nul
setlocal
title Goz Iletisim kurulumu
set "KAYNAK=%~dp0GozIletisim"
if not exist "%KAYNAK%\GozIletisim.exe" if exist "%~dp0..\GozIletisim\GozIletisim.exe" set "KAYNAK=%~dp0..\GozIletisim"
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

rem Program aciksa dosyalari kilitler, guncelleme sessizce yarim kalirdi: once kapat
tasklist /fi "imagename eq GozIletisim.exe" 2>nul | find /i "GozIletisim.exe" >nul
if not errorlevel 1 (
  echo Goz Iletisim su an acik. Guncelleme icin kapatilacak.
  choice /c EH /m "Program kapatilsin mi? (E=Evet, H=Hayir - kurulum iptal)"
  if errorlevel 2 exit /b 1
  taskkill /im GozIletisim.exe /f >nul 2>&1
  timeout /t 2 /nobreak >nul
)

echo Kuruluyor: %HEDEF%
if not exist "%HEDEF%" mkdir "%HEDEF%"

rem Programi ve ekranlari guncelle; kisisel dosyalari (ayarlar, ogrenilen kelimeler, kayitli cumleler, notlar, listeler) koru
robocopy "%KAYNAK%" "%HEDEF%" /E /XF settings.json ogrenilen_kelimeler.json kayitli_cumleler.txt notlar.json oynatma_listeleri.json /R:3 /W:2 /NFL /NDL /NJH /NJS /NP >nul
if errorlevel 8 (
  echo.
  echo HATA: Dosyalar kopyalanamadi. Program hala acik olabilir ya da klasor kilitli.
  echo Bilgisayari yeniden baslatip Kur.bat'i tekrar calistirin.
  pause
  exit /b 1
)
for %%F in (settings.json ogrenilen_kelimeler.json kayitli_cumleler.txt) do (
  if not exist "%HEDEF%\%%F" if exist "%KAYNAK%\%%F" copy /y "%KAYNAK%\%%F" "%HEDEF%\" >nul
)

rem 0.8.1: "Beni yalniz birakmayin." varsayilan kayitli cumlelerden cikarildi; eski kurulumdaki listeden de sil (diger cumlelere dokunmaz)
if exist "%HEDEF%\kayitli_cumleler.txt" powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$f='%HEDEF%\kayitli_cumleler.txt'; $l=[IO.File]::ReadAllLines($f,[Text.Encoding]::UTF8); $k=@($l | Where-Object { $_.Trim() -ne ('Beni yaln'+[char]0x131+'z b'+[char]0x131+'rakmay'+[char]0x131+'n.') }); if($k.Count -ne $l.Count){ [IO.File]::WriteAllLines($f,[string[]]$k,(New-Object Text.UTF8Encoding $true)) }" >nul 2>&1

rem Istege bagli: Kur.bat'in yanina konan openai_anahtar.txt programa aktarilir.
rem Program ilk acilista anahtari bu bilgisayarda sifreler ve duz dosyayi siler.
rem Not Defteri dosyayi cogu zaman "openai_anahtar.txt.txt" diye kaydeder: onu da kabul et
for %%A in ("%~dp0openai_anahtar.txt" "%~dp0openai_anahtar.txt.txt") do (
  if exist %%A (
    copy /y %%A "%HEDEF%\openai_anahtar.txt" >nul
    echo OpenAI anahtari eklendi. Program ilk acilista sifreleyip saklayacak.
  )
)

rem Istege bagli: Kur.bat'in yanina konan tobii_stream_engine.dll (Tobii'den indirilen, 64 bit) programin tobii klasorune kopyalanir
if exist "%~dp0tobii_stream_engine.dll" (
  if not exist "%HEDEF%\tobii" mkdir "%HEDEF%\tobii"
  copy /y "%~dp0tobii_stream_engine.dll" "%HEDEF%\tobii\" >nul
  echo Tobii dosyasi ^(tobii_stream_engine.dll^) eklendi.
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

rem Kontrol listesi: cihaz geldigi gun eksik ne var, kurulumda gorulsun
echo.
echo ---- Kontrol ----
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$h='%HEDEF%'; $d=@((Join-Path $h 'tobii_stream_engine.dll'),(Join-Path $h 'tobii\tobii_stream_engine.dll')) | Where-Object { Test-Path $_ }; if(-not $d){ foreach($r in @($env:ProgramFiles,$env:ProgramW6432)){ if($r -and (Test-Path (Join-Path $r 'Tobii'))){ $d=@(Get-ChildItem (Join-Path $r 'Tobii') -Recurse -Filter tobii_stream_engine.dll -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName) } } }; if($d){ 'Tobii dosyasi: VAR  ('+@($d)[0]+')' } else { 'Tobii dosyasi: YOK  - Tobii goz izleyici icin tobii_stream_engine.dll gerekir (BENIOKU.txt bolum 3). Fare ile calisir.' }; $tr=$false; foreach($k in 'HKLM:\SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens','HKLM:\SOFTWARE\Microsoft\Speech\Voices\Tokens','HKLM:\SOFTWARE\WOW6432Node\Microsoft\Speech\Voices\Tokens'){ Get-ChildItem $k -ErrorAction SilentlyContinue | ForEach-Object { $l=[string](Get-ItemProperty (Join-Path $_.PSPath 'Attributes') -ErrorAction SilentlyContinue).Language; if((($l -split ';') | ForEach-Object { $_.Trim().TrimStart('0') }) -contains '41f' -or $_.PSChildName -match 'trTR'){ $tr=$true } } }; if($tr){ 'Turkce ses: VAR' } else { 'Turkce ses: YOK  - Ayarlar > Saat ve dil > Konusma > Ses ekle > Turkce (yoksa cumleler bozuk okunur)' }"
echo -----------------
echo.
echo Kurulum tamam. Masaustundeki "Goz Iletisim" kisayolu ile acabilirsiniz.
echo Programdan cikmak icin klavyede Esc tusuna basin.
echo.
choice /c EH /m "Simdi acilsin mi?"
if errorlevel 2 exit /b 0
start "" "%HEDEF%\GozIletisim.exe"
