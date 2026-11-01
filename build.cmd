@echo off
rem Compila o LegendaTV.exe com o compilador C# que vem no Windows (.NET Framework 4)
rem e copia o ffmpeg.exe e o ffprobe.exe para dist\LegendaTV.
rem Defina FFMPEG_DIR para usar outra pasta com o ffmpeg (padrão: o do Chocolatey).
setlocal
set "ROOT=%~dp0"
set "OUT=%ROOT%dist\LegendaTV"
set "OBJ=%ROOT%obj"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not defined FFMPEG_DIR set "FFMPEG_DIR=%ProgramData%\chocolatey\lib\ffmpeg\tools\ffmpeg\bin"
set CSCFLAGS=/nologo /codepage:65001 /optimize+ /warn:4 /warnaserror+

if not exist "%OUT%" mkdir "%OUT%"
if not exist "%OBJ%" mkdir "%OBJ%"

rem O ícone sai do mesmo desenho do cabeçalho da janela (src\Logo.cs).
"%CSC%" %CSCFLAGS% /target:exe /out:"%OBJ%\MakeIcon.exe" /r:System.Drawing.dll ^
  "%ROOT%tools\MakeIcon.cs" "%ROOT%src\Logo.cs" "%ROOT%src\Shapes.cs"
if errorlevel 1 exit /b 1
"%OBJ%\MakeIcon.exe" "%OBJ%\LegendaTV.ico"
if errorlevel 1 exit /b 1

"%CSC%" %CSCFLAGS% /target:winexe /out:"%OUT%\LegendaTV.exe" ^
  /win32icon:"%OBJ%\LegendaTV.ico" /resource:"%OBJ%\LegendaTV.ico",LegendaTV.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "%ROOT%src\*.cs"
if errorlevel 1 exit /b 1

for %%T in (ffmpeg ffprobe) do (
  if not exist "%FFMPEG_DIR%\%%T.exe" (
    echo Nao encontrei %FFMPEG_DIR%\%%T.exe. Defina FFMPEG_DIR com a pasta do ffmpeg.
    exit /b 1
  )
  copy /y "%FFMPEG_DIR%\%%T.exe" "%OUT%\%%T.exe" >nul || exit /b 1
)
copy /y "%ROOT%LEIA-ME.txt" "%OUT%\LEIA-ME.txt" >nul || exit /b 1
echo Pronto: %OUT%
