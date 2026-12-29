# Стенд и воспроизведение

[Результаты](comparison.md) · [Файлы](../testdata/README.md) · [Решение](../docs/decisions/001-reuse.md)

## Среда

Windows 11, Ryzen 9 7900X, 64 ГиБ ОЗУ. Для Pelli и Picturesque использованы Docker Desktop с движком 29.9.2, WSL2 и Linux amd64 на Debian 13. Сборка и получение зависимостей отделены от испытаний. Для анализа закрытой выборки сеть контейнеров отключена, каталог входа и каталог инструментов доступны только для чтения. Каждому приложению выделен отдельный каталог записи. GPU не использовался.

Параметры контейнеров Pelli и Picturesque — `--network none --read-only --cpus=4 --memory=6g --pids-limit 256 --tmpfs /tmp:rw,size=768m`. Переменные `HOME=/tmp`, `RAYON_NUM_THREADS=4`, `VIPS_CONCURRENCY=4`, `OMP_NUM_THREADS=4`, `OPENBLAS_NUM_THREADS=1`. Для запуска нужны Python 3, GNU time, libstdc++6, libssl3t64, libvips42t64 и libraw23t64. Вход смонтирован в `/input`, бинарники в `/tools`, модели Pelli в `/models`, результаты в `/out`. Не монтировать домашнюю папку, исходный архив или сокет Docker.

## Сборка CLI

| Проект | Ревизия и лицензия кода | Что запускалось |
|---|---|---|
| Pelli Instant 1.2.0 | [4168ee5](https://github.com/Synapsr/Pelli-Instant/tree/4168ee578fadf8ce921248190cc4ec4c8bff28ef), MIT | `pelli-cull analyze` с Standard и с пустым каталогом весов |
| Picturesque 0.2.2 | [03151df](https://github.com/denyszorinets/picturesque/tree/03151dfe6d660260d98f42729bc49496a6cf4a75), GPL-3.0-or-later | `picturesque-devserver` и его локальный API |
| Facet | [4d96aad](https://github.com/ncoevoet/facet/tree/4d96aad289ed79ee8a7e3fdf1e6dfbb88a95829f), MIT | Только отдельные функции текущего checkout. Полный контейнер другой ревизии |

Использован Rust 1.99.1 на Debian trixie, g++, make, pkg-config, libssl-dev, libvips-dev, libraw-dev, curl и Python 3. В сборочной среде задать `RUSTUP_TOOLCHAIN=1.99.1-x86_64-unknown-linux-gnu`, `CARGO_BUILD_JOBS=8`, `CARGO_PROFILE_RELEASE_LTO=false`, `CARGO_PROFILE_RELEASE_CODEGEN_UNITS=16`. В корне Pelli выполнить `cargo build --locked --release -p cull-cli`. В Bookworm были ошибки линковки `__isoc23_strtol` и `_M_replace_cold`. В trixie CLI собрался. [Команды анализа и лицензии весов](culling.md).

В корне Picturesque выполнить `cargo build --locked --release -p picturesque-devserver`. Для режима с ONNX дополнительно выполнить `bash scripts/ort-dylib.sh release` и положить `libonnxruntime.so` рядом с бинарником. В проверенном окружении также присутствовала `libwebgpu_dawn.so`. Список `list_models` подтвердил установку clip-image (1 216 297 719 байт, MIT), faces (44 062 265, MIT и Apache-2.0) и pose (39 636 400, Apache-2.0). Лицензии здесь указаны по ответу проекта. Модель critic не использовалась. Базовый прогон выполнен при `ai_unavailable`. Этот сервер разработки не предназначен для публикации в сети.

Для повторения сценария в Picturesque создать пустые `PICTURESQUE_DATA_DIR` и `library_root` на каждую группу. Запускать devserver внутри изолированного контейнера, проверить `GET /api/health` на `127.0.0.1:5174`. Далее выполнять POST к `/api/commands/<имя>` с JSON.

1. Задать `update_settings` с `library_root`. Для каждого входа вызвать `list_import_sources` и при отсутствии пути — `add_import_source` с `path` и `watch=false`.
2. Вызвать `scan_import_sources` с `id`. Каждые 100 мс опрашивать `pipeline_status` и `analysis_status`. Дождаться 1,2 с без активного сканирования, очереди и анализа. Фиксировать время начала этого интервала, таймаут 240 с. Читать `VmHWM` из `/proc/<pid>/status`. Для Pelli пик RSS даёт GNU time.
3. Сохранить `query_photos` с `limit=200` и `pipeline_jobs`. Повторить проход, не очищая базу. Для A02 использовать три запуска first → card → card, затем в отдельной базе card → first. Сверить SHA-256 файлов в библиотеке с ожидаемыми входами.
4. На CHART12.JPG передать в `set_decisions` массив `changes` с `photo_id`, `flag=pick` и `rating=5`. В `start_export` задать отдельный `destination`, `query.min_rating=5`, `include_sidecars=true`. Дождаться `export_status`, проверить хеш JPEG и XMP через XML-парсер.

## Facet

Для полного прогона использован CPU-образ `ghcr.io/ncoevoet/facet@sha256:a396aae05da49f1565999ee418d5f3356bd761cc851ad48a3ca4563bcc6a7732`, [ревизия образа](https://github.com/ncoevoet/facet/tree/def5df88267d48745723507bd91f24bde46568fc). Профиль `FACET_VRAM_PROFILE=legacy`, `FACET_LICENSING_MODE=commercial`. Выбор профиля не заменяет проверку условий весов. CLIP ViT-L/14, SFace, YuNet и Q-ReAlign, локальный кеш около 4 ГБ. Прогрев `facet.py /control --single-pass` на одной открытой мишени с получением зависимостей завершился за 330,4 с. Это время не использовать для прогноза скорости.

На 30 фотографиях с лимитом 4 CPU и 9 ГиБ, четырьмя обработчиками и запрошенным пакетом 16 стенд перестал отвечать. В журнале размер пакета уменьшен до 12. Повтор на контролях с лимитом 2 CPU и 6 ГиБ и размером пакета 1 остановлен из-за сокращения свободного места на хосте. Причина сбоя не изолирована. Не повторять на диске с малым запасом, контролировать фактическое свободное место хоста, подкачку и память. Из этих попыток нельзя вывести минимальные требования Facet.

[Лёгкая проверка](probes/facet_cpu.py) выполнялась отдельно на Windows с CPython 3.12.11, numpy 2.6.0, opencv-python-headless 4.14.0.94, pillow 12.3.0, ImageHash 4.3.2, psutil 7.2.2, PyWavelets 1.10.0, scipy 1.18.1. Установить эти зависимости в отдельное окружение и использовать доверенную копию исходников `4d96aad`. Скрипт исполняет код из переданного каталога. Из корня Frakeeper выполнить следующую команду.

~~~sh
python -B bench/probes/facet_cpu.py "$FACET_SOURCE" "$WORK"
~~~

В `WORK` должны быть `controls` и `sequences`. Третий необязательный аргумент — каталог с изолированными тестовыми копиями JPEG. Замер двух проходов включает декодирование и расчёт резкости, исключает импорт модулей. `peak_wset` измеряется для всего процесса Windows. Эти цифры не эквивалентны Linux RSS. HEIF в этом прогоне не тестировался. Python и Rust требуются только для исследования.
