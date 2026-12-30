# Патентатор: ИС подачи заявления и получение патента (ПИС 2026)

## Описание проекта

Учебный аналог портала государственных услуг по дисциплине «Проектирование информационных систем» (Тема 6, пункты 6.1–6.3 дорожной карты) на стеке **ASP.NET Core (.NET 10) + Entity Framework Core (SQLite)** и статическом фронтенде (`HTML + SCSS/CSS + модульный JS` без бизнес-логики в браузере):

- **Пункт 6.1:** создание платёжной сессии авансового платежа НДФЛ (сумма рассчитывается на сервере по тарифу из БД), защищённое авторизацией и проверкой владельца подтверждение операции в учебном банковском шлюзе (`BankGateway:Mode` в конфигурации, без принятия решения `approved` с клиента), сохранение и выдача квитанции, серверная проверка применимости услуги (граждане из таблицы `config_eligible_citizenships`, исключения: ВКС, члены семей ВКС, участники программы переселения и члены их семей).
- **Пункт 6.2:** подбор и серверная проверка подразделения по структурированной территории обслуживания (`serviced_cities`, `serviced_districts`), серверная выдача списка доступных платежей и флагов допустимости действий, перечень обязательных документов из БД, расчёт крайнего срока подачи от даты въезда, очередь инспектора своего подразделения, отметка проверки документов (`SetDocumentVerification`), оптимистичная блокировка при изменении статуса, доработка заявления с подбором подразделений по `stay_address`, валидацией даты въезда не позже первоначальной `submittedAt`, выбором типов и загрузкой нескольких файлов (`OfficerId` сбрасывается, а просрочка пересчитывается относительно первоначальной `submittedAt`), повторное использование платежа после отказа.
- **Пункт 6.3:** выпуск патента с серией, территорией и сроком явки из БД, фиксация очной выдачи с обязательной явной сверкой данных и запретом повторной выдачи, фиксация превышения срока явки, атомарное исправление опечаток в одной транзакции.

### Структура `solution/`

Решение `solution/Patentator.sln` построено по слоистой архитектуре из `classes.md`:

- `solution/Patentator.Domain/`: перечисления (`Role`, `PaymentStatus`, `ApplicationStatus`, `DocumentType`, `TypoRequestStatus`), доменные сущности (`Division`, `User`, `SmsConfirmation`, `Session`, `NdflPayment`, `PatentApplication`, `ApplicationDocument`, `RevisionRequest`, `StatusHistory`, `Patent`, `TypoCorrectionRequest`), политики и валидатор (`PatentRulesPolicy`, `ApplicationValidator`), контракты `ChangeBundle` и `SaveResult`.
- `solution/Patentator.Application/`: интерфейсы (`IPatentRepository`, `IPaymentGatewayClient`), модели/DTO результатов и сервисы сценариев (`AuthService`, `PatentApplicationService`, `PatentOfficerService`).
- `solution/Patentator.Infrastructure/`: `AppDbContext`, EF Core миграции со стартовым сидингом (`InitialCreate`), потокобезопасный `PatentRepository` (с транзакциями, оптимистичной блокировкой и атомарной привязкой платежа) и учебный банковский шлюз `PaymentGatewayClient`.
- `solution/Patentator.Web/`: `Program.cs` (автоприменение миграций, DI, конфигурация `BankGateway`, обработка ошибок `401`/`403`/`400`/`404`/`409`/`500`), REST API контроллеры (`AuthController`, `PatentController`, `OfficerController`, `BankGatewayController`), строгие DTO и статический фронтенд в `wwwroot/` (`index.html`, `styles/styles.scss`, `styles/styles.css`, класс `PatentApplicationForm` с переходом на вход при `401`, отдельные модули форм в `js/forms/` и представлений кабинетов в `js/views/`).
- `solution/Patentator.Tests/`: unit- и HTTP интеграционные тесты (`xUnit` + `WebApplicationFactory`).

Видеоотчёт с демонстрацией размещается в `report/demo.mp4`.

## Состав команды

Команда "P2P Micro-SaaS Pro Max 15ТБ 100 кв/м 5G 4.7GHz(в разгоне) M3-competition черного цвета." (Тема 6):
- Алиев Альберт Динарович
- Булатов Илья Андреевич
- Литвинов Ярослав Витальевич

## Инструкция по запуску

### Требования
- **.NET SDK 10.0** (`dotnet --version`).

### Миграции БД (SQLite)

При запуске `Patentator.Web` миграции EF Core применяются автоматически (файл БД по умолчанию создаётся в `solution/data/patentator.db`). При необходимости можно применить миграции вручную:

```bash
cd solution
dotnet ef database update --project Patentator.Infrastructure --startup-project Patentator.Infrastructure
```

### Запуск веб-приложения

```bash
dotnet run --project solution/Patentator.Web --urls http://127.0.0.1:8000
```

После запуска откройте в браузере: `http://127.0.0.1:8000`.

### Вход в систему (роли и SMS-код)
- Учебный SMS-код для регистрации и входа: `123456`.
- **Заявитель:** регистрация доступна на странице `#/register`.
- **Сотрудники МВД / ПВС МВД (засеваются миграцией `InitialCreate`):**
  - `+79001110001`: ОВМ УМВД по г. Тюмени;
  - `+79001110002`: Филиал ФГУП ПВС МВД России по Тюменской области.

### Запуск автотестов

```bash
dotnet test solution/Patentator.sln --verbosity normal
```
