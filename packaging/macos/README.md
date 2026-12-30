# Frakeeper для Apple Silicon

Экспериментальная сборка для macOS 14 или новее. Использует системный `/usr/bin/perl`, поставляемую среду .NET 10 и вложенные бинарники arm64. Перед первым импортом проверьте её на копиях. Архив не подписан сертификатом Developer ID, не нотарифицирован и не проверен запуском на Mac. Не отключайте защиты macOS для установки.

## Сборка из корня проекта

Нужны Node.js 24, .NET SDK 10, Python 3.11+ и curl. Исходный каталог публикации должен быть пуст. Скрипт проверяет контрольные суммы двух внешних архивов. Если файлы уже находятся в `artifacts/packaging`, повторно их не скачивает.

~~~sh
npm --prefix frontend ci
npm --prefix frontend run build
dotnet publish backend/src/Frakeeper.Api -c Release -r osx-arm64 --self-contained true -o artifacts/macos-arm64
python3 packaging/macos/pack.py artifacts/macos-arm64 artifacts/Frakeeper-macos-arm64.tar.gz
~~~

## Запуск локальной сборки

Проверьте `shasum -a 256 -c Frakeeper-macos-arm64.tar.gz.sha256` рядом с архивом. Распакуйте пакет и запустите `./Frakeeper/Frakeeper.command`. Откройте http://127.0.0.1:5180. Для завершения нажмите Ctrl+C в терминале. В домашнем каталоге `~/Library/Application Support/Frakeeper` находятся папка `Incoming`, архив `library`, `cache` и `state`. Если пароль не настроен, он находится в `state/owner-password.txt`. Для другой папки задайте `Frakeeper__Home` до запуска. Не запускайте несколько процессов поверх одной базы.

Для доступа к карте задайте `Frakeeper__Sources__0__Id=card` и `Frakeeper__Sources__0__Path` с абсолютным путём к её каталогу DCIM. При отключении карта должна отображаться как недоступная. Для индексации выбирайте Index, для копии в архив — Copy. Программе нужны права чтения на этот том. Если macOS не даёт доступ, проверьте разрешение на съёмные носители у процесса, запустившего приложение.

## Состав и условия

- [Оболочка NetVips и нативный libvips](https://github.com/kleisauke/net-vips) из пакета arm64 и SQLite входят в публикацию .NET.
- [ExifTool 13.71](https://exiftool.org/) с модулями Perl, распространяется на условиях Perl. В комплекте сохранены документы исходного пакета.
- [FFmpeg и FFprobe для Darwin arm64](https://github.com/binmgr/ffmpeg/releases/tag/v9.1) берутся из отдельной сборки binmgr v9.1. Условия и рецепты сборки приведены [у поставщика](https://github.com/binmgr/ffmpeg/tree/v9.1). Это комплект для локальной проверки. До публичного распространения бинарников проверить лицензии всех библиотек и подготовить соответствующие исходники и уведомления.
