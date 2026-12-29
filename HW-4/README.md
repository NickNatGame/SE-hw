# ВышМаркет (ДЗ 4)

## Запуск

Нужен Docker Engine/Desktop с Docker Compose v2. Команды выполнять из HW-4:

```bash
docker compose up --build -d
```

Первый запуск загружает образы, восстанавливает NuGet-пакеты и создаёт схемы БД.
Готовность можно проверить командой bash scripts/wait-ready.sh (нужен `curl`) или открыть
`http://localhost:5100/orders/health/ready` и
`http://localhost:5100/payments/health/ready`, оба должны вернуть `Healthy`.

| Адрес | Назначение |
| --- | --- |
| http://localhost:5100 | Gateway, перенаправление на Swagger Orders |
| http://localhost:5100/orders/swagger/index.html | Swagger Orders через Gateway |
| http://localhost:5100/payments/swagger/index.html | Swagger Payments через Gateway |
| http://localhost:5101/swagger | Orders напрямую, для отладки |
| http://localhost:5102/swagger | Payments напрямую, для отладки |
| http://localhost:15672 | RabbitMQ Management, market / market-local-password |

Все опубликованные порты привязаны к localhost. Dockerfile общий, каждый сервис собирается в отдельный образ
через build argument SERVICE.
```bash
docker compose logs -f orders payments gateway
docker compose down
```

down сохраняет данные. docker compose down -v удаляет все счета, заказы и сообщения.

## Прогон через Postman

Импортировать VyshMarket.postman_collection.json, запустить всю коллекцию
по порядку через Collection Runner. Переменная baseUrl по умолчанию
`http://localhost:5100`. Первый запрос генерирует нового пользователя и ключи,
поэтому повторный запуск работает на уже заполненной БД.

Коллекция охватывает все API: создание счёта, пополнение, баланс, создание заказа,
список, отдельный заказ/статус. Включены успешная оплата, оба отказа, повторные
запросы, конфликт ключей, чужой заказ и ошибки входных данных. Для асинхронной
оплаты Runner повторяет GET до конечного статуса с ограничением числа попыток.

Из терминала коллекцию можно запустить через Postman CLI.
```bash
postman collection run postman/VyshMarket.postman_collection.json --bail
```

## Ручной сценарий

Пример для bash:

```bash
USER_ID=11111111-1111-4111-8111-111111111111
curl -i -X POST http://localhost:5100/api/accounts \
  -H "X-User-Id: $USER_ID"

curl -i -X POST http://localhost:5100/api/accounts/topups \
  -H "X-User-Id: $USER_ID" \
  -H 'Idempotency-Key: 22222222-2222-4222-8222-222222222222' \
  -H 'Content-Type: application/json' -d '{"amount":100.01}'

curl -i -X POST http://localhost:5100/api/orders \
  -H "X-User-Id: $USER_ID" \
  -H 'Idempotency-Key: 33333333-3333-4333-8333-333333333333' \
  -H 'Content-Type: application/json' \
  -d '{"amount":12.34,"description":"Книга по КПО"}'

curl http://localhost:5100/api/orders -H "X-User-Id: $USER_ID"
curl http://localhost:5100/api/accounts/balance -H "X-User-Id: $USER_ID"
```

POST заказа возвращает 202 Accepted, Location и заказ со статусом NEW.
Получить итог: GET /api/orders/ID_ИЗ_ОТВЕТА с тем же заголовком пользователя.
После оплаты статус станет FINISHED, баланс 87.67. При недостатке денег будет CANCELLED / InsufficientFunds, при отсутствии счёта
CANCELLED / AccountNotFound.

## Контракт HTTP API

X-User-Id обязательный непустой UUID на каждом бизнес-запросе. Это переданный инфраструктурой user_id. Обращение к чужому заказу возвращает 404.

| Метод и путь | Тело / дополнительные параметры | Успех |
| --- | --- | --- |
| `POST /api/accounts` | Нет | 201, счёт с нулевым балансом |
| `POST /api/accounts/topups` | `{"amount":100.01}`, `Idempotency-Key` | 200, сумма и баланс после операции |
| `GET /api/accounts/balance` | Нет | 200, текущий баланс |
| `POST /api/orders` | `{"amount":12.34,"description":"Книга"}`, `Idempotency-Key` | 202, созданный заказ |
| `GET /api/orders` | `limit=50`, `offset=0` | 200, массив заказов пользователя |
| `GET /api/orders/{orderId}` | UUID заказа | 200, заказ, статус и причина отказа |

Список упорядочен по времени создания убывающе, затем по ID, `limit` от 1 до 200,
`offset` отт 0 до 1000000. Суммы `decimal` с максимум двумя значащими десятичными после запятой (ну копейки), от 0.01 до 1 000 000 000 RUB включительно. Такой же максимум
у баланса. Суммы с долями копейки отклоняются, округления нет.

Ошибки:
400 некорректный JSON/UUID в заголовке/сумма/описание или отсутствующий заголовок
404 нет счёта/заказа
409 счёт уже существует, конфликт ключа или превышение
максимума баланса
503 временная недоступность БД

`Idempotency-Key` обязателен для пополнений и заказов и уникален в пределах
пользователя и операции. Повтор с тем же содержимым возвращает прежнюю операцию,
другое содержимое с тем же ключом 409. У пополнения `balanceAfter` баланс непосредственно после исходного пополнения, поэтому при повторе это снимок прошлого. За актуальным балансом обращаться к GET. Ключи сохраняются без TTL.

## Архитектура и код

```mermaid
flowchart LR
    client[Клиент] --> gateway[API Gateway / YARP]
    gateway --> orders[Orders Service]
    gateway --> payments[Payments Service]
    orders --> odb[(Orders PostgreSQL)]
    payments --> pdb[(Payments PostgreSQL)]
    orders -->|PaymentRequested| broker[RabbitMQ]
    broker -->|PaymentRequested| payments
    payments -->|PaymentCompleted| broker
    broker -->|PaymentCompleted| orders
```

Gateway хранит только конфигурацию маршрутов. Не создаёт заказы, не считает деньги
и не оркестрирует оплату. Бизнес-сервисы не вызывают друг друга по HTTP и не
обращаются к чужой БД. Два PostgreSQL-контейнера, разные пользователи и volumes
исключают скрытую общую транзакцию между сервисами.

```text
HW-4/
├── src/
│   ├── ApiGateway/             маршрутизация и конфигурация
│   ├── OrdersService/
│   │   ├── Api/                HTTP-контроллер и DTO запроса
│   │   ├── Application/        создание/чтение заказов, обработка результатов
│   │   ├── Domain/             правила описания и статусов
│   │   ├── Infrastructure/     схема Orders
│   │   └── Program.cs          DI, инициализация, запуск
│   ├── PaymentsService/
│   │   ├── Api/                HTTP-контроллер и DTO запроса
│   │   ├── Application/        счета, пополнения, обработка запросов оплаты
│   │   ├── Domain/             решение об успехе/отказе оплаты
│   │   ├── Infrastructure/     схема Payments
│   │   └── Program.cs          DI, инициализация, запуск
│   ├── Market.Contracts/       версионированные события, правила денег
│   └── Market.Infrastructure/  PostgreSQL, Inbox/Outbox workers, RabbitMQ, HTTP-ошибки
├── tests/
│   └── Market.Tests/           доменные, интеграционные и сквозные проверки
├── scripts/                    запуск, ожидание готовности и общая проверка
└── postman/                    коллекция с проверками ответов
```

В сервисах слои представлены папками. Домен не знает о HTTP, SQL или RabbitMQ,
прикладные сценарии явно управляют локальной транзакцией через Npgsql. Отдельный
универсальный repository поверх SQL здесь не вводится. Общее инфраструктурное поведение
вынесено в библиотеку, `Program.cs` содержит только сборку приложения.
Схемы создаются идемпотентным DDL при запуске.

## Сценарий и границы транзакций

```mermaid
sequenceDiagram
    participant C as Клиент
    participant O as Orders + БД Orders
    participant Q as RabbitMQ
    participant P as Payments + БД Payments
    C->>O: POST /api/orders
    O->>O: INSERT order NEW + INSERT outbox
    O-->>C: 202 Accepted + Location
    O->>Q: Outbox worker: publish + publisher confirm
    O->>O: Отметить outbox опубликованным
    Q->>P: PaymentRequested (возможен повтор)
    P->>P: сохранить в Inbox
    P-->>Q: ACK после commit Inbox
    P->>P: Inbox worker: дедупликация заказа,<br/>блокировка счёта, списание/отказ,<br/>payment + outbox + processed Inbox
    P->>Q: Outbox worker: PaymentCompleted + confirm
    P->>P: Отметить outbox опубликованным
    Q->>O: PaymentCompleted (возможен повтор)
    O->>O: сохранить в Inbox
    O-->>Q: ACK после commit Inbox
    O->>O: Inbox worker: NEW → FINISHED/CANCELLED,<br/>отметить Inbox обработанным
    C->>O: GET /api/orders/{id}
    O-->>C: Конечный статус
```

События имеют UUID messageId, orderId, userId, целую amountMinor.
PaymentCompleted также содержит succeeded и failureReason.

### Transactional Outbox

Orders сохраняет заказ и PaymentRequested одним commit. Payments сохраняет
списание/отказ, уникальную запись payments, PaymentCompleted и обработанный
Inbox одним commit. Отсутствует промежуток между изменением бд и отправлением заиси.
Если брокер принял сообщение, а процесс упал до отметки в БД, строка отправится
повторно. Это ожидаемая at-least-once доставка.

### Transactional Inbox и effectively exactly once

Consumer подтверждает брокеру сообщение только после commit Inbox. У Inbox
первичный ключ message_id. Повтор одного события не создаёт вторую задачу,
повторное использование ID с другим содержимым отклоняется.

В Orders проверяются существование заказа, владелец и сумма результата.
Конечный статус не меняется, идентичный повтор безопасен, противоречивый итог
помещается в Inbox. Это защищает и от дублей с новыми ID.

### Конкурентный баланс

Счёт один на пользователя благодаря PRIMARY KEY. Пополнение и списание берут
одну блокировку строки accounts ... FOR UPDATE, затем используют атомарный balance_minor = balance_minor ± amount. Списание дополнительно имеет
условие `balance_minor >= amount`, тк CHECK в БД запрещает отрицательный баланс.
Чтение и запись разделены только внутри одной транзакции с удерживаемой
блокировкой, потери обновлений и овердрафт невозможны.

Параллельные оплаты упорядочиваются блокировкой. Если денег на все заказы нет,
успешными станут те, которые первыми получили средства. Между пополнением и
платежом нет обещания глобального порядка сообщений, важна сохранность денег.

### Сбои, повторы и диагностика

При недоступности RabbitMQ события сохраняются в Outbox и отправляются после восстановления. Входящие сообщения подтверждаются только после сохранения в Inbox. Повторы проверяются по message_id и order_id, поэтому один заказ не приводит к повторному списанию.

При ошибке во время оплаты транзакция откатывается целиком. Временные ошибки приводят к повторным попыткам, некорректные сообщения отправляются в отдельную очередь или сохраняются в Inbox с причиной отказа.

Для диагностики доступны логи сервисов и RabbitMQ Management. /health/live проверяет работу процесса, /health/ready это доступность БД сервиса.

## Тестирование

Без Docker, только доменные проверки:

```bash
dotnet test VyshMarket.sln -c Release -p:EnableProjectDataOnBuild=false
```

Интеграционные тесты в этом режиме явно помечены Skipped.

Тесты проверяют:

- граничные денежные значения, доли копейки, переполнение, описание и валидность событий
- 30 одновременных повторов одного заказа, один заказ и одна запись Outbox
- повторные сообщения с одинаковыми и разными ID, одно списание и один результат
- 100 параллельных оплат при балансе на 50, 50 успехов, 50 отказов, баланс 0
- 100 пополнений одновременно со 100 списаниями, точный итоговый баланс
- 30 повторных пополнений с одним ключом, одно зачисление
- искусственную ошибку после списания и записи Outbox, полный откат, затем успешный повтор
- запрет смены конечного статуса, сверку владельца, изоляцию чужих заказов
- реальный сквозной обмен через RabbitMQ, дубли в брокере, отправку плохого JSON
- все шесть HTTP API, ошибки валидации, идемпотентность и доступность Swagger через Gateway.

Полная автоматическая проверка (Docker + .NET SDK 8 + Bash + curl + Postman CLI):

```bash
bash scripts/verify.sh
```

## Запуск сервисов без контейнеров

PostgreSQL и RabbitMQ всё равно необходимы. Скрипт запускает только инфраструктуру
в Docker, собирает решение и поднимает три процесса .NET на 5100/5101/5102:

```bash
bash scripts/run-local.sh
```

Ctrl+C останавливает все три процесса, БД и брокер остаются запущенными. Не
запускать одновременно с контейнерами сервисов на тех же портах. Для ручного
запуска из `HW-4` в трёх терминалах:

```bash
dotnet run --project src/OrdersService -- --urls http://localhost:5101
dotnet run --project src/PaymentsService -- --urls http://localhost:5102
dotnet run --project src/ApiGateway -- --urls http://localhost:5100
```
