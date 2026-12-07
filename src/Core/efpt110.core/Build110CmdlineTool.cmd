

cd /d "%~dp0"

dotnet publish -o bin\Release\net11.0\publish -f net11.0 -c Release --no-self-contained

if errorlevel 1 exit /b %errorlevel%

del bin\Release\net11.0\publish\efpt.exe

"C:\Program Files\7-Zip\7z.exe" a efpt110.exe.zip .\bin\Release\net11.0\publish\efpt.*

if errorlevel 1 exit /b %errorlevel%

move /Y efpt110.exe.zip ..\..\GUI\lib\

pause
