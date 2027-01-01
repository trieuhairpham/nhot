@echo off
chcp 65001 >nul
cd /d "%~dp0"
title nhot - xem thử
dotnet --list-sdks 2>nul | findstr /b "10." >nul
if errorlevel 1 (
  echo Máy chưa có .NET 10 SDK. Đang mở trang tải, cài xong thì mở lại file này.
  start "" https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)
echo Đang tắt nhot đã cài, rồi chạy nhot từ code...
taskkill /im nhot.exe /f >nul 2>&1
echo.
echo  Sửa file trong src\nhot\ui rồi lưu: giao diện đổi ngay.
echo  Sửa file .cs rồi lưu: app tự tắt và mở lại.
echo  Đóng cửa sổ này để dừng.
echo.
dotnet watch --project src\nhot --no-hot-reload run
pause
