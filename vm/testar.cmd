@echo off
rem Roda dentro da Area Restrita: verificacao do nucleo, linha de comando e depois a janela.
set D=%USERPROFILE%\Desktop\Sonda
xcopy /e /i /y /q C:\origem\app "%D%" >nul
copy /y C:\origem\vm\exemplo.csv "%D%" >nul
del /q C:\saida\*.* 2>nul

echo Verificacao do nucleo...
C:\origem\testes\Testes.exe > C:\saida\nucleo.txt 2>&1
echo codigo de saida: %errorlevel% >> C:\saida\nucleo.txt
type C:\saida\nucleo.txt

echo.
echo Linha de comando (o esperado e 1, porque ha hosts offline)...
start "" /wait "%D%\Sonda.exe" --arquivo "%D%\exemplo.csv" --rodada 4 --csv C:\saida\linha.csv
echo codigo de saida: %errorlevel% > C:\saida\linha.txt
type C:\saida\linha.txt

echo.
echo Abrindo a janela. Ao fechar a Sonda, o erro.log (se houver) vai para vm\saida.
start "" /wait "%D%\Sonda.exe"
if exist "%D%\erro.log" (copy /y "%D%\erro.log" C:\saida\ >nul) else echo sem erro.log > C:\saida\sem-erros.txt
echo Pronto.
