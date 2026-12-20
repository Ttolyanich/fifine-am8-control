# Fifine AM8 Control (Unofficial)

Лёгкая неофициальная утилита для Windows 10/11 для управления USB-микрофоном **Fifine AmpliGame AM8** (и другими стандартными USB-микрофонами), работающая полностью без прав администратора.

![Fifine AM8 Control](docs/screenshot.jpg)

## Возможности

- **Аппаратный Mute с синхронизацией LED** — переключение Mute в приложении, глобальным хоткеем или через системный драйвер (включая кнопку Mute на геймпаде PS5 DualSense) синхронно переключает зелёный/красный индикатор на корпусе Fifine AM8.
- **Громкость (Gain) + Volume Lock** — точная регулировка усиления (`%` и `dB`) с «замком громкости», который не даёт Discord, играм или Windows сбивать уровень микрофона.
- **Anti-Clip защита** — автоматически мягко снижает усиление, если голос превышает заданный порог и уходит в перегруз.
- **Real-time Monitor (Sidetone) + 5-полосный EQ** — низколатентное прослушивание себя в наушниках через WASAPI с интерактивным параметрическим эквалайзером (`20Hz – 20KHz`, `±12 dB`), готовыми пресетами и экспортом в `.json` / формат **Equalizer APO (`.txt`)**.
- **Нативные уведомления Windows + звуковой сигнал** — системные уведомления Windows с анти-спамом (debounce) и мягкий двухтоновый сигнал при переключении Mute.
- **Индикатор и тёмное меню в системном трее** — иконка микрофона в стиле Windows 11, меняющая цвет верхней части (зелёный / красный с перечёркиванием), тёмное контекстное меню в стиле приложения, сворачивание в трей при закрытии, защита от двойного запуска и автозапуск с Windows.
- **Улучшения звука Windows** — автоматическое определение любого системного шумодава/APO (Microsoft Voice Clarity, AMD Noise Suppression, Realtek Audio Effects и др.) с обновлением статуса в реальном времени без прав администратора и быстрым переходом к его параметрам.

> **Примечание по RGB-подсветке:** на обычном Fifine AM8 (`VID_3142&PID_A010`) контроллер RGB-подсветки аппаратно изолирован от USB-шины и управляется только сенсорной кнопкой на корпусе.

## Установка

Скачайте последний установщик **`FifineAM8Control_Setup_1.0.3.exe`** из раздела [**Releases**](https://github.com/Ttolyanich/fifine-am8-control/releases/latest):
- устанавливается в `%LocalAppData%\Programs\Fifine AM8 Control` **без прав администратора**;
- включает деинсталлятор (отображается в «Установленные приложения» Windows);
- поддерживает опциональный автозапуск с Windows (свёрнутым в трей).

## Сборка из исходников

Требования: **.NET 10 SDK (Windows)**, **WebView2 Runtime** (встроен в Windows 11), опционально **Inno Setup 6** для сборки установщика.

```powershell
# Сборка Release
dotnet publish FifineAm8Control.csproj -c Release -r win-x64 --self-contained false -o publish

# Сборка установщика (Inno Setup 6)
ISCC.exe installer.iss
```

## Disclaimer

This is an **unofficial**, independent open-source utility created for personal convenience. It is **not affiliated with, endorsed by, or sponsored by FIFINE Technology**. All product names, logos, and trademarks are the property of their respective owners. The application uses only standard Windows Core Audio / WASAPI APIs.
