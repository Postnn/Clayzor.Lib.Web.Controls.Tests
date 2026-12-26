# Stores · сравнение UI-01–04

Реальные снимки двух версий Clayzor в Chrome 159.0.8154.113 на Windows. Для просмотра в исходном размере откройте PNG. В каждой паре совпадают данные, viewport, тема и плотность, масштаб 100%. Исходное приложение 1fa683b4, карточка, план и печать 8e9c70f, итоговый поиск 2d1c1af. Для последнего уточнения о надписи поиска и размере 35 отдельно показан переход с 8e9c70f на 2d1c1af. [Все 244 пар измерений, хеши и тесты](measurements.json).

Это локальный Blazor Server на loopback с теми же Razor-компонентами и статикой. База и настройки заменены синтетическими ответами. Строки иллюстративны, например в тесте банковской карточки общий ресурс подписан «Товары». Предупреждения оставлены на месте. Запись, внешняя печать и отправки отключены. Реальные черновики и ACK здесь не моделируются, для них использованы отдельные bUnit-тесты. Владелец передал пять снимков V4 в ходе работы. Сверены склад без отчётов, транзитный счёт, семь фильтров, выдача и план. Оригиналы с данными не опубликованы. Прямое визуальное сравнение формы печати с V4 остаётся BLOCKED. Компоновка реконструирована по [Store.aspx](https://github.com/KescoDev/Kesco.App.Web.V4.Stores/blob/ef702c191c66222b38a50a771f2cf22e13d8cb63/Stores/Store.aspx), [Search.aspx](https://github.com/KescoDev/Kesco.App.Web.V4.Stores/blob/ef702c191c66222b38a50a771f2cf22e13d8cb63/Stores/Search.aspx), [StoreOrder.aspx](https://github.com/KescoDev/Kesco.App.Web.V4.Stores/blob/ef702c191c66222b38a50a771f2cf22e13d8cb63/Stores/StoreOrder.aspx), [StorePerson.aspx](https://github.com/KescoDev/Kesco.App.Web.V4.Stores/blob/ef702c191c66222b38a50a771f2cf22e13d8cb63/Stores/StorePerson.aspx), [CSS](https://github.com/KescoDev/Kesco.App.Web.V4.Stores/blob/ef702c191c66222b38a50a771f2cf22e13d8cb63/Stores/Kesco.Stores.css) и [ресурсам RU](https://github.com/KescoDev/Kesco.Lib.Localization/blob/6249acedf9c8b0dcb6cc0387c27afbd37eee8317/ResContainer.ru.resx).

## Методика

Размеры 1920×1080, 1366×768, 651×800, 650×800, 480×800, 360×800, 320×720 для светлой обычной темы. На остальных пяти сочетаниях Classic Light/Dark и трёх плотностей основные формы сняты при ширине 1920, 1366, 650 и 360. Полная строка — строка tbody, целиком находящаяся по вертикали под заголовком и в видимых границах прокручиваемых предков. Горизонтальная прокрутка таблицы учитывается отдельно. На 320–480 при обычной плотности раскрытый поиск требует прокрутки карточной строки ClayGrid. На ширине 1366 у панели всех условий остаётся вертикальная прокрутка. На 1920 при обычной плотности все условия помещаются. Переключение языков и групп, автофокус и Enter проверялись отдельно. [Результат вставки 2 и 4 после позиции 0 по Enter](plan-enter.png).

## Повтор

Соберите тестовый проект с нужным вариантом Stores. В каталоге тестового проекта установите STORES_UI_FIXTURE в путь к отдельному пустому локальному каталогу. Запустите в одном терминале `dotnet test -c Release --no-build --filter FullyQualifiedName~StoreUiBrowserTests.RenderLocal`. После появления файла url в этом каталоге в другом терминале выполните `node Stores161/capture.cjs <каталог> all`, затем с тем же каталогом `extra`. Для режима `reference` используйте отдельный каталог с копией файла url. Для новой версии дополнительно доступны `search` и `keys`. В конце создайте пустой файл stop в каталоге. Требуется установленный Google Chrome, отдельный временный профиль создаётся автоматически. Тестовый проект использует исключительно ScriptedConnection. Не направляйте сценарий на рабочий экземпляр.

### Склад без панели отчётов · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-warehouse-1366-light-comfortable.png)](before-warehouse-1366-light-comfortable.png) | [![После](after-warehouse-1366-light-comfortable.png)](after-warehouse-1366-light-comfortable.png) |

### Транзитный счёт с отчётом · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-transit-1366-light-comfortable.png)](before-transit-1366-light-comfortable.png) | [![После](after-transit-1366-light-comfortable.png)](after-transit-1366-light-comfortable.png) |

### Семь условий по образцу владельца · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-seven-1366-light-comfortable.png)](before-seven-1366-light-comfortable.png) | [![После](after-seven-1366-light-comfortable.png)](after-seven-1366-light-comfortable.png) |

### Выдача в том же профиле · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-result-1366-light-comfortable.png)](before-result-1366-light-comfortable.png) | [![После](after-result-1366-light-comfortable.png)](after-result-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 6 → 10.

### План без выделения · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-reports-1366-light-comfortable.png)](before-reports-1366-light-comfortable.png) | [![После](after-reports-1366-light-comfortable.png)](after-reports-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 11 → 12.

### Размер страницы 35 · до последнего уточнения и после · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-size35-1366-light-comfortable.png)](before-size35-1366-light-comfortable.png) | [![После](after-size35-1366-light-comfortable.png)](after-size35-1366-light-comfortable.png) |

### Карточка склада · 1920 × 1080 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-card-1920-light-comfortable.png)](before-card-1920-light-comfortable.png) | [![После](after-card-1920-light-comfortable.png)](after-card-1920-light-comfortable.png) |

### Карточка склада · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-card-1366-light-comfortable.png)](before-card-1366-light-comfortable.png) | [![После](after-card-1366-light-comfortable.png)](after-card-1366-light-comfortable.png) |

### Карточка склада · 360 × 800 · classic:dark · compact

| До | После |
|---|---|
| [![До](before-card-360-dark-compact.png)](before-card-360-dark-compact.png) | [![После](after-card-360-dark-compact.png)](after-card-360-dark-compact.png) |

### Раскрытый поиск · 1920 × 1080 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-search-1920-light-comfortable.png)](before-search-1920-light-comfortable.png) | [![После](after-search-1920-light-comfortable.png)](after-search-1920-light-comfortable.png) |

Полностью видимых строк из 36 — 13 → 13.

### Раскрытый поиск · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-search-1366-light-comfortable.png)](before-search-1366-light-comfortable.png) | [![После](after-search-1366-light-comfortable.png)](after-search-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 2 → 4.

### Раскрытый поиск · 360 × 800 · classic:dark · compact

| До | После |
|---|---|
| [![До](before-search-360-dark-compact.png)](before-search-360-dark-compact.png) | [![После](after-search-360-dark-compact.png)](after-search-360-dark-compact.png) |

Полностью видимых строк из 36 — 0 → 1.

### План отчёта · 1920 × 1080 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-plan-1920-light-comfortable.png)](before-plan-1920-light-comfortable.png) | [![После](after-plan-1920-light-comfortable.png)](after-plan-1920-light-comfortable.png) |

Полностью видимых строк из 36 — 19 → 20.

### План отчёта · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-plan-1366-light-comfortable.png)](before-plan-1366-light-comfortable.png) | [![После](after-plan-1366-light-comfortable.png)](after-plan-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 10 → 12.

### План отчёта · 360 × 800 · classic:dark · compact

| До | После |
|---|---|
| [![До](before-plan-360-dark-compact.png)](before-plan-360-dark-compact.png) | [![После](after-plan-360-dark-compact.png)](after-plan-360-dark-compact.png) |

Полностью видимых строк из 36 — 3 → 2.

### Реквизиты с валютным счётом · 1920 × 1080 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-print-1920-light-comfortable.png)](before-print-1920-light-comfortable.png) | [![После](after-print-1920-light-comfortable.png)](after-print-1920-light-comfortable.png) |

### Реквизиты с валютным счётом · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-print-1366-light-comfortable.png)](before-print-1366-light-comfortable.png) | [![После](after-print-1366-light-comfortable.png)](after-print-1366-light-comfortable.png) |

### Реквизиты с валютным счётом · 360 × 800 · classic:dark · compact

| До | После |
|---|---|
| [![До](before-print-360-dark-compact.png)](before-print-360-dark-compact.png) | [![После](after-print-360-dark-compact.png)](after-print-360-dark-compact.png) |

### Счёт типа 2 · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-bank-1366-light-comfortable.png)](before-bank-1366-light-comfortable.png) | [![После](after-bank-1366-light-comfortable.png)](after-bank-1366-light-comfortable.png) |

### Создание · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-new-1366-light-comfortable.png)](before-new-1366-light-comfortable.png) | [![После](after-new-1366-light-comfortable.png)](after-new-1366-light-comfortable.png) |

### Нет доступа · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-denied-1366-light-comfortable.png)](before-denied-1366-light-comfortable.png) | [![После](after-denied-1366-light-comfortable.png)](after-denied-1366-light-comfortable.png) |

### Длинный ввод · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-long-1366-light-comfortable.png)](before-long-1366-light-comfortable.png) | [![После](after-long-1366-light-comfortable.png)](after-long-1366-light-comfortable.png) |

### Свёрнутый поиск · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-collapsed-1366-light-comfortable.png)](before-collapsed-1366-light-comfortable.png) | [![После](after-collapsed-1366-light-comfortable.png)](after-collapsed-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 6 → 10.

### Настройка · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-setup-1366-light-comfortable.png)](before-setup-1366-light-comfortable.png) | [![После](after-setup-1366-light-comfortable.png)](after-setup-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 4 → 7.

### Выбор и несколько ограничений · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-choice-1366-light-comfortable.png)](before-choice-1366-light-comfortable.png) | [![После](after-choice-1366-light-comfortable.png)](after-choice-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 1 → 3.

### Пустая выдача · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-empty-1366-light-comfortable.png)](before-empty-1366-light-comfortable.png) | [![После](after-empty-1366-light-comfortable.png)](after-empty-1366-light-comfortable.png) |

### Подтверждение исключения · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-confirm-1366-light-comfortable.png)](before-confirm-1366-light-comfortable.png) | [![После](after-confirm-1366-light-comfortable.png)](after-confirm-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 11 → 12.

### Нет выделения · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-planEmpty-1366-light-comfortable.png)](before-planEmpty-1366-light-comfortable.png) | [![После](after-planEmpty-1366-light-comfortable.png)](after-planEmpty-1366-light-comfortable.png) |

Полностью видимых строк из 36 — 11 → 12.

### Реквизиты EN · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-english-1366-light-comfortable.png)](before-english-1366-light-comfortable.png) | [![После](after-english-1366-light-comfortable.png)](after-english-1366-light-comfortable.png) |

### Нет счетов · 1366 × 768 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-noAccounts-1366-light-comfortable.png)](before-noAccounts-1366-light-comfortable.png) | [![После](after-noAccounts-1366-light-comfortable.png)](after-noAccounts-1366-light-comfortable.png) |

### Фильтры · 651 × 800 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-search-651-light-comfortable.png)](before-search-651-light-comfortable.png) | [![После](after-search-651-light-comfortable.png)](after-search-651-light-comfortable.png) |

Полностью видимых строк из 36 — 1 → 1.

### Фильтры · 650 × 800 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-search-650-light-comfortable.png)](before-search-650-light-comfortable.png) | [![После](after-search-650-light-comfortable.png)](after-search-650-light-comfortable.png) |

Полностью видимых строк из 36 — 1 → 4.

### Фильтры · 320 × 720 · classic:light · comfortable

| До | После |
|---|---|
| [![До](before-search-320-light-comfortable.png)](before-search-320-light-comfortable.png) | [![После](after-search-320-light-comfortable.png)](after-search-320-light-comfortable.png) |

Полностью видимых строк из 36 — 0 → 0.
