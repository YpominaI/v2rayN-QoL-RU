# Сборки Desktop 7.25.6

Для проверки используйте отдельную машину или тестовую учётную запись без рабочих профилей v2rayN. Установленные приложения могут использовать общий каталог данных с оригинальным клиентом. Уведомления QoL пока ориентированы на выпуски Windows x64.

| Артефакт GitHub Actions | Пакеты |
| --- | --- |
| `qol-ru-windows-x64` | Windows x64, ZIP |
| `qol-ru-win-arm64` | Windows ARM64, ZIP |
| `qol-ru-win-x86` | Windows x86, ZIP |
| `qol-ru-linux-x64` | Linux x64, ZIP, DEB, RPM |
| `qol-ru-linux-arm64` | Linux ARM64, ZIP, DEB, RPM |
| `qol-ru-osx-arm64` | macOS Apple Silicon, ZIP с `.app` и DMG |

## Запуск

```sh
gh workflow run qol-release.yml -R YpominaI/v2rayN-QoL-RU \
  --ref candidates/desktop-platforms -f platforms=true
```

По умолчанию собирается только Windows x64. Задания идут параллельно. Перед распространением проверьте, что весь запуск прошёл успешно, включая тесты ServiceLib в задании Windows x64. Workflow не публикует релиз.

Desktop собирается из текущего коммита. Скрипт `scripts/desktop-candidate.ps1` сверяет SHA-256 соответствующего ZIP [v2rayN 7.25.6](https://github.com/2dust/v2rayN/releases/tag/7.25.6), берёт оттуда AmazTool и `bin`, добавляет RUv1 и лицензии. Источник конкретного комплекта указан в `licenses/LICENSE-PlatformSource.txt`. Таблица в `THIRD-PARTY.md` описывает Windows x64. Состав и версии ядер на других платформах могут отличаться.

## Сборка для macOS

Если GitHub не выделяет машину Apple Silicon, добавьте `-f mac_runner=macos-15-intel`. На Intel Mac скрипт проверит архитектуру ARM64 через `lipo` без запуска ядер.

При недоступности обоих типов Mac параметры `-f mac_only=true -f mac_runner=ubuntu-24.04` запускают только кросс-сборку переносного ZIP для macOS ARM64. Внутри лежат исполняемый файл `v2rayN` и его зависимости. В этом режиме нет `.app`, DMG и проверки `codesign`. Linux проверяет формат Mach-O ARM64, содержимое архива и права запуска. Для проверки работоспособности нужен Mac.

## Как проверить подпись

С [релиза](https://github.com/YpominaI/v2rayN-QoL-RU/releases/tag/v7.25.6-qol.4) скачайте пакет и одноимённый файл с суффиксом `.sig.json`. Он содержит подписанную аттестацию GitHub в формате Sigstore JSON. Если используете артефакт Actions, сначала распакуйте внешний архив. Для проверки через GitHub CLI подставьте имя пакета и полный SHA коммита. Для выпуска 4 это `c45f5a1b27cd1a538eee9a3034b0a3a7786035c6`.

```sh
gh attestation verify "<пакет>" --bundle "<пакет>.sig.json" \
  -R YpominaI/v2rayN-QoL-RU --source-digest "<SHA>" \
  --signer-workflow YpominaI/v2rayN-QoL-RU/.github/workflows/qol-release.yml \
  --deny-self-hosted-runners
```

Проверка связывает содержимое пакета с исходным коммитом и процессом сборки. Для macOS предусмотрена локальная подпись ad hoc. Сертификата Developer ID и нотариального заверения Apple нет. Gatekeeper может заблокировать запуск.

## Перед выпуском

На каждой целевой системе проверьте запуск интерфейса, импорт и обновление подписки, сохранность данных после перезапуска, работу ядер и RUv1 без сети. Отдельно проверьте системный прокси, DNS, запрос прав, TUN и восстановление сети при выходе. Для DEB и RPM нужны установка, обновление и удаление в чистых системах соответствующего семейства. Для Windows x86 дополнительно проверьте доступность драйвера TUN. Windows-функции вроде привязки службы zapret не входят в проверки Linux и macOS.
