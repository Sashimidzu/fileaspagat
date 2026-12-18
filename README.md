# mi5a · Файлообменник

ASP.NET Core 8 Minimal API, Identity (cookie на час), EF Core SQLite, Swagger. Интерфейс на русском без сборки JS.

## Тестовый пользователь

Из корня проекта с установленным .NET 8 SDK запустите

```sh
dotnet run --launch-profile Demo
```

Откройте [страницу входа](http://localhost:5080/login). Логин **`demo`**, пароль **`Demo123!`**. У пользователя обычные права без доступа к администрированию.

При первом запуске в кабинете появятся `report.pdf`, `login.png` и `register.png`. Попробуйте найти `png`, скачать отчёт или загрузить архив. При перезапуске изменения сохраняются.

Профиль Demo предназначен для localhost. Пароль общедоступен, поэтому используйте только учебные файлы. База и файлы хранятся отдельно в `demo-data/`. Обычный запуск не создаёт тестовую учётную запись.

![Личный кабинет после загрузки архива](docs/screenshots/files.png)

<details>
<summary>Скриншоты интерфейса и Swagger</summary>

| Регистрация | Вход |
| --- | --- |
| ![Регистрация](docs/screenshots/register.png) | ![Вход](docs/screenshots/login.png) |
| **Загрузка архива** | **Поиск по имени** |
| ![Индикатор загрузки](docs/screenshots/upload.png) | ![Поиск](docs/screenshots/search.png) |
| **Сведения о файле** | **Создание ссылки** |
| ![Сведения](docs/screenshots/details.png) | ![Ссылка](docs/screenshots/share.png) |
| **Публичное скачивание** | **Панель администратора** |
| ![Скачивание](docs/screenshots/download.png) | ![Администрирование](docs/screenshots/admin.png) |

![Swagger UI](docs/screenshots/swagger.png)

</details>

[Все 10 скриншотов](docs/screenshots) · [Отчёт в PDF](report.pdf)

## Локальный запуск

Установите .NET 8 SDK. В терминале macOS или Linux из каталога проекта выполните

```sh
export ASPNETCORE_ENVIRONMENT=Development
# Для создания admin при первом запуске. Введите сложный пароль.
read -rs AdminPassword
export AdminPassword
dotnet run --urls http://localhost:5080
```

Откройте http://localhost:5080/register или войдите как admin на /login. Пароль от 8 символов с цифрой, прописной и строчной латинскими буквами и спецсимволом. После создания администратора переменную можно убрать (unset AdminPassword). Для production настройте HTTPS-адрес и сертификат Kestrel.

## Работа с файлами

В /files/upload перетащите PDF, JPEG, PNG или ZIP до 100 МиБ каждый. Проверяются расширение, MIME и сигнатура. Лимит MaxMB и каталог Storage заданы в appsettings.json. В data/share.db находятся метаданные и журнал, в data/uploads/{userId} — содержимое. Используйте отдельный каталог только для этого сервиса.

В /files нажмите имя файла. Можно изменить имя, удалить файл или создать одну действующую ссылку. Каждый публичный GET, включая Range, расходует одно скачивание. Повторная выдача заменяет ссылку. **По истечении срока фоновая очистка удаляет сам файл** в течение часа. Отзыв ссылки до истечения срока снимает таймер. Исчерпание числа скачиваний закрывает доступ по ссылке.

## API

Войдите через браузер и откройте [/swagger](http://localhost:5080/swagger) в том же браузере. Пример для curl с профилем Demo

```sh
api=http://localhost:5080/api
jar=$(mktemp)
curl -c "$jar" -H 'Content-Type: application/json' -d '{"username":"demo","password":"Demo123!"}' "$api/auth/login"
curl -b "$jar" -F 'file=@report.pdf' "$api/files"
curl -b "$jar" "$api/files?q=report&sort=name&page=1"
rm "$jar"
```

Program.cs содержит маршруты и настройку приложения. Models.cs определяет контекст, модели, проверку форматов и ежечасную очистку. wwwroot содержит интерфейс. Роль Admin даёт доступ ко всем файлам, статистике и управлению пользователями в /admin.
