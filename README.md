# CLR Launcher — avok4do studio

Minecraft-лаунчер на **C# / WPF (.NET 8)** для Windows: ванила, Fabric / Forge / NeoForge, моды Modrinth с иконками и популярными подборками **без API-ключей**, аккаунты **CLR** (свои скины, друзья и приглашения), Ely.by, офлайн, «Буст ФПС», разбор крашей.

> Создано **avok4do studio** · брендинг в заголовке окна, боковой панели, мастере настройки и на сайте [avok4dostudio.ru](https://avok4dostudio.ru).

## Установка

Готовые файлы — в [Releases](https://github.com/noespaes/CLR-Launcher/releases):

- **CLRLauncherSetup.exe** — установщик с интерфейсом и анимациями: сам скачает и распакует лаунчер, создаст ярлыки и запустит его.
- **CLR.Launcher.exe** — портативная самодостаточная версия одним файлом (без установки и без .NET).

Также установщик доступен на [avok4dostudio.ru](https://avok4dostudio.ru).

## Что умеет

- **Аккаунт CLR** (`avok4dostudio.ru`) — регистрация и вход прямо в лаунчере или на сайте; загрузка своего PNG-скина (64×64 / 64×32 / 128×128, модели Steve/Alex), скин применяется в игре через `authlib-injector` и Yggdrasil-эндпоинты сайта; список друзей со статусом «в игре / адрес сервера», запросы в друзья и приглашения играть.
- **Моды Modrinth без API-ключей** — вкладка «Моды»: если строка поиска пуста, показываются **самые популярные моды** с иконками проектов; при поиске учитываются точная версия Minecraft и лоадер. Установка с проверкой SHA1 и обязательных зависимостей, кнопка «Папка mods».
- **Аккаунты Ely.by, офлайн и Microsoft** — Ely.by с 2FA/TOTP и скинами/капцами через `authlib-injector`; офлайн по нику; Microsoft через device code (нужен собственный Azure Client ID).
- **⚡ Буст ФПС** — подбирает совместимые моды под выбранные версию и лоадер (Sodium/Embeddium, Lithium, Entity Culling, FerriteCore, ModernFix, Iris/Oculus + Fabric API), проверяет jar и зависимости и включает JVM-флаги G1GC.
- **Версии** — официальный манифест Mojang (release / snapshot / old); версия и лоадер выбираются прямо на Главной.
- **Лоадеры** — **Fabric**, **Forge**, **NeoForge**: установка нужной версии при первом запуске.
- **Логи и разбор крашей** — автоматический анализ `crash-reports` и `latest.log`, определение конкретного мода-виновника.
- **Java** — авто-поиск и автоматическая загрузка нужной версии Adoptium Temurin (8 / 17 / 21 / 25; для MC 26.x нужна Java 25).
- **Мастер первой настройки** — предложение создать/войти в аккаунт CLR (можно пропустить и играть офлайн), ник, версия и лоадер, память, буст ФПС.

## Требования

- Windows, интернет (Java и зависимости скачиваются автоматически)
- [.NET 8 SDK](https://dotnet.microsoft.com/download) для сборки из исходников

## Сборка и запуск

```powershell
dotnet build CLR.Launcher.sln -c Release
dotnet run --project src/CLR.Launcher/CLR.Launcher.csproj
```

Или откройте `CLR.Launcher.sln` в Visual Studio / Rider.

## Быстрый старт

1. При первом запуске пройдите мастер настройки: можно создать аккаунт CLR (скин, друзья, приглашения) или нажать «Пропустить — играть офлайн».
2. Выберите версию Minecraft и лоадер на Главной и нажмите **«ИГРАТЬ»**.
3. Откройте **«🟣 Аккаунт CLR»**, чтобы зарегистрироваться, загрузить скин, добавить друзей и пригласить их играть (тот же аккаунт работает и на сайте).
4. Откройте **«🧩 Моды (Modrinth)»** — без запроса увидятся популярные моды с иконками; введите название для поиска под вашу версию.
5. Если игра упала, откройте **«📄 Логи и краши»** — там будет указан файл мода, вызвавший ошибку.

API-ключи для Modrinth, Ely.by и CLR не требуются.

## Серверная часть (сайт)

В каталоге `server/` лежит бекенд аккаунтов CLR:

- `server/clr_api.php` — PHP 8.5 API: регистрация/вход (bcrypt), токены, скины, друзья, приглашения, presence и Yggdrasil-эндпоинты для `authlib-injector`. Хранит данные в JSON вне веб-корня (`/var/lib/avok4do/clr`), сkin-файлы в `media/clr-skins/`.
- `server/nginx-clr.conf` — маршрутизация `/clr/*` на `clr_api.php`.
- `site/` — вкладка CLR Launcher для сайта `avok4dostudio.ru`, стили, JS и инжектор `inject.py`.

## Вход через Microsoft

Нужен **Azure App Client ID** (публичный клиент) с разрешением `XboxLive.signin`:

1. Создайте приложение в Azure Portal → App registrations → *Mobile and desktop applications*.
2. Добавьте разрешение `XboxLive.signin`.
3. Вставьте Client ID на вкладке «Аккаунты» и нажмите «Войти через Microsoft».

## Структура проекта

```
src/CLR.Launcher/
  Models/        # Модели версий, лоадеров, Modrinth, CLR/ELY/Microsoft, настроек
  Services/      # Версии, лоадеры, Modrinth, CLR API, буст ФПС, запуск, Java, разбор крашей
  Auth/          # Ely.by (authserver + authlib-injector), Microsoft OAuth, офлайн
  ViewModels/    # MVVM-логика главного окна
  MainWindow.*   # WPF UI
src/CLR.Installer/  # Установщик CLR Launcher (анимированный WPF UI)
server/          # CLR Accounts API + конфиг nginx
site/            # Интеграция вкладки CLR Launcher на avok4dostudio.ru
```

## Лицензия

MIT.
