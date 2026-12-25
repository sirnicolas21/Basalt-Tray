@echo off
rem Builds bin\Release\net11.0-windows\win-x64\publish\BasaltTray.exe. With a Basalt folder named in BasaltTray.csproj.user
rem it is also copied there: exit the tray app first.
rem The same as a Release build in Visual Studio 2026 (BasaltTray.slnx).
dotnet build "%~dp0BasaltTray.csproj" -c Release -nologo -v:minimal && echo Built.
pause
