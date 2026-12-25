# Контракт профиля

## Файлы

| Файл в каталоге профиля | Назначение |
|---|---|
| `profile.json` | `title` и необязательный массив `systemTypes`. Пустой фильтр включает все примитивы v2. |
| `pipeline.lua` | Точка входа `main` и обработчик `on_cell_edited` для редактируемых таблиц |
| `map_catalog.lua` | Отдельный адаптер каталога. Загружается только при предпросмотре. |
| Другие `*.lua` | Общие функции. Файлы исполняются в порядке имён, затем исполняется `pipeline.lua`. |
| `catalog.sqlite` | Необязательный справочник. Таблицы читаются в режиме ReadOnly, имена столбцов сохраняются. SQL NULL становится nil, BLOB передаётся строкой Base64. |
| `template.xlsx` | Шаблон с листами по идентификаторам таблиц. Первая строка отведена заголовкам, данные начинаются с A2. Стили и другие листы сохраняются. |
| `widgets/index.html` | Необязательная отдельная страница. Упаковщик переносит `widgets/` в `widgets/ancad-web/profiles/<id>/`. Оболочка покажет ссылку. Общие библиотеки доступны по `../../vendor/`. |

Устанавливайте доверенные профили. Каждый вызов получает отдельное окружение MoonSharp с базовыми функциями и библиотеками для строк, таблиц и математики. Файловые операции и типы CLR скриптам не передаются. Один вызов ограничен 20 млн инструкций. Все сохраняемые между вызовами данные возвращайте в состоянии. Переменные окружения Lua между вызовами не сохраняются.

## Lua

`main(entities, CATALOG, context)` получает массив с индексами от 1, справочник и таблицу с ключами `profile` и `scope`. Глобальная переменная `CATALOG` указывает на тот же справочник. Например, `CATALOG.cables[1].rating` содержит поле первой строки таблицы cables. Порядок SQL-строк не гарантируется.

Пример одного объекта после подстановки значений шаблона и вычисления CalculatedString средствами Core.

```lua
{
  handle = "1A52", template = "Unit", systemType = "Device", geomLength = 1,
  props = {Load = 12, NMO_Name = "Насос", conn_Feeder = "ЩР-1 / Гр. 1", ELAmperage = "12"},
  repeats = {conn = {{index = 1, SL = "Л-1", HeadDev = "ЩР-1", HeadGroup = "Гр. 1"}}},
  warnings = {}
}
```

Скалярные параметры сохраняют тип. CalculatedString даёт строку. Табличные параметры становятся массивами строк. У каждой записи Repeat поле `index` сохраняет номер в DWG даже при пропусках. Отсутствующие значения, включая длину неприменимого типа объекта, читаются как nil. Входные и выходные данные состоят из строк, конечных чисел, логических значений, последовательных массивов и таблиц со строковыми ключами. Новая пустая таблица Lua экспортируется как массив. Не возвращайте циклы и функции.

Минимальный профиль только для чтения выглядит так.

```lua
function main(entities, CATALOG, context)
    local rows, tree = {}, {}
    for _, e in ipairs(entities) do
        rows[#rows + 1] = {id = e.handle, handles = {e.handle}, length = e.geomLength}
        tree[#tree + 1] = {text = e.handle, handles = {e.handle}, children = {}}
    end
    return {ui = {tree = tree, diagnostics = {}, tables = {{
        id = "lengths", title = "Длины", rows = rows,
        columns = {{field = "id", title = "Handle"}, {field = "length", title = "Длина"}}
    }}}, updates = {}}
end
```

`on_cell_edited(state, change, CATALOG)` получает весь предыдущий результат и `change = {entityId, field, value}`. Можно вернуть новое состояние или изменить переданное и вернуть nil. Сохраните в результате `main` дополнительные ключи, например `entities`, если они нужны при пересчёте. В описании колонки поддерживаются редакторы `input`, `number` и `tickCross`. Без `editor` колонка доступна только для чтения. Ключ `id` строки передаётся как `entityId`. Массив `handles` задаёт выделение для строки и узла дерева. В `diagnostics` передавайте строки.

Массив `updates` должен содержать **все** ещё не записанные изменения. Элемент имеет вид `{handle = "1A4F", id = "CABLE_Name", value = "W2"}`. Допустимы только handles из этого чтения и доступные для записи скалярные поля, включая существующие поля Repeat по полному Id. При успешной записи массив очищается. Проверки схемы, типа, размеров (255 байт на строку, 16 383 байта на объект) и запись выполняются через Core в одной транзакции. Для сброса кэша уже загруженной палитры используется её внутренний `AutoCadSchemaCaches.ValuesFor(document)` и публичный метод `Invalidate`. При смене версии палитры проверьте совместимость этого API.

## POST /rpc

Пример тела запроса с заголовком `Content-Type: application/json`.

```json
{"id":"read-1","type":"command","command":"XDW_SYNC_FROM_DWG","parameters":{"profile":"electrical","scope":"modelspace"}}
```

Ответ AcadHttpServer содержит тот же `id`, `type = "response"`, `status = "ok"` и `result`. При `status = "error"` сообщение находится в `error.code`. Ошибка Lua содержит имя файла и позицию. Проверяйте также `result.errors` записи.

| Команда | parameters | result |
|---|---|---|
| XDW_GET_PROFILES | `{}` | `profiles[]` с полями `id`, `title`, `widget` |
| XDW_SYNC_FROM_DWG | `profile`, `scope` равен `modelspace` или `selection` | `ui`, `pendingUpdatesCount`, `session` |
| XDW_UPDATE_STATE | `profile`, `entityId`, `field`, `value` | `ui`, `pendingUpdatesCount`, `session` |
| XDW_WRITE_TO_DWG | `profile` | `updatedEntities`, `errors[]` |
| XDW_SELECT_IN_DWG | `handles[]`, `zoom` | `selected` |
| XDW_EXPORT_XLSX | `profile`, `sheet` равен `id` таблицы | `downloadUrl` под `/widgets/_exports/` |
| XDW_SAVE_SNAPSHOT | `profile`, необязательный `path` | `saved`, `path` |

При обращении к прочитанным данным передавайте также `session` из последнего чтения, как делает оболочка. Это предотвращает запись по устаревшей странице при смене активного документа или повторном чтении в другой вкладке. Без этого параметра используется текущий сеанс активного документа для указанного профиля.

`path` задаёт новое имя с расширением `.sqlite` в каталоге снимков. Допустим полный путь в этом каталоге. Без имени создаётся уникальное. Перезапись и выход за пределы каталога запрещены. Таблица `snapshot` хранит `profile`, `created_utc` и `state` (JSON результата Lua).

В используемой ревизии AcadHttpServer лимит JSON составляет 1 МиБ при глубине до 32, файла виджета — 8 МиБ. Сервер ожидает RPC 5 секунд. Для крупных моделей используйте фильтр или выделение и возвращайте только нужные браузеру поля в `ui`. Тайм-аут не отменяет уже начатую операцию в AutoCAD. После тайм-аута записи проверьте данные чертежа перед повторной отправкой.

## Каталог BDNEW_ZCAD_v2

Команды модуля `ANCadCatalog` используют тот же POST `/rpc`. В таблице приведены имена после префикса `CATALOG.`. Регистр команды не важен. Необязательный параметр `database` задаёт ожидаемый путь активной базы для защиты от смены файла в другом окне.

| Команда | Вход | Поля result |
|---|---|---|
| LIST_DBS | {} | paths, activePath, profiles с адаптерами |
| SELECT_DB | path из paths | те же поля, сброс предпросмотров |
| GET_TREE | {} | categories с children и series |
| GET_DEVICES | categoryId, seriesId, search (необязательные) | devices, включая вложенные категории |
| GET_DEVICE | deviceId | [DeviceDto](../src/Shared/Models/Models.cs) |
| SAVE_DEVICE | device, id=0 для создания | сохранённая карточка |
| GET_ENUMS | {} | enums с items |
| SEL_GET | {} | columns из SelDevicesSet, items с cells по id колонок |
| SEL_UPDATE | items с deviceId, quantity и note | полный состав после замены в одной транзакции |
| SEL_EXPORT_XLSX | templateName — имя профиля с template.xlsx или пустая строка для новой книги | downloadUrl |
| MAP_TO_DWG | profileId, deviceId, handles | pendingChanges, session |
| WRITE_TO_DWG | session | updatedEntities |

В карточке `parameters[].effectiveValue` хранит текст из представления, `value` — собственное значение int, float, bool или string, `enumKey` — ключ EnumItems. Для сброса к значению шаблона задайте null. Объект `template` выбирается по изделию, серии и категории в таком порядке. Поля базы в `templateParameters`, `files`, `symbol` сохраняют исходные имена. Пути `ugo_svg` и `ugo_dxf` считаются от страницы виджета. Примерные обозначения из `catalog/graphics/symbols` можно заменить в поставке.

В Lua доступен фасад только для чтения. Функция `catalog.get_device("DEV_ABB_S201_C16")` возвращает копию карточки или nil. Функция `catalog.find("SWITCHGEAR", {ELCurrent=16, TripCurve="C"})` отбирает изделия по коду категории и равенству всех заданных характеристик. Функция `catalog.get_enums()` возвращает справочники. Прежняя переменная `CATALOG` в конвейере профиля остаётся независимой.

Для нового адаптера создайте `profiles/<id>/map_catalog.lua`. Файл читается на каждый предпросмотр. Список операций проверяется на принадлежность исходным handles. Вторая операция в примере вставляет определение блока, уже существующее в DWG, в точке вставки исходного блока или нижней границе габаритов примитива. При ошибке отменяется весь пакет.

```lua
function map_catalog(device, entities)
    local changes = {}
    for _, entity in ipairs(entities) do
        -- entity.xdata содержит пары type/value, attributes индексируются тегом.
        table.insert(changes, {handle=entity.handle, key="Label", value=device.name})
        if entity.attributes.INSERT_UGO == "1" and device.symbol then
            table.insert(changes, {handle=entity.handle, block=device.symbol.code})
        end
    end
    return changes
end
```

Адаптер `catalog_default` использует имена codezcad из TemplateParameters. В примере `electrical` предусмотрены поля Label, CABLE_Name и Load тестовой схемы. Метаданные formula передаются как текст для обработки профилем. Сверьте правила с используемой схемой перед записью. Последний предпросмотр заменяет предыдущий для того же документа. После успешной записи или закрытия документа токен недействителен.
