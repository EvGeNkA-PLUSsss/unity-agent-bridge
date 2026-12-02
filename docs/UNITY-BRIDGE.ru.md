# Agent Bridge — мост агента к редактору Unity

Локальный HTTP-мост между ИИ-агентом (мной) и **запущенным** редактором Unity.
Позволяет агенту видеть сцену, создавать и править объекты, читать консоль,
делать снимки и запускать Play Mode — без MCP, без сторонних пакетов, без доступа в интернет.

Порт: `127.0.0.1:8787` (только локально, снаружи недоступен).

---

## Файлы

| Путь | Назначение |
|---|---|
| `Unity/Need a Ride/Assets/Editor/AgentBridge/BridgeServer.cs` | HTTP-сервер на `TcpListener`, очередь задач в главный поток редактора |
| `.../AgentBridge/BridgeCommands.cs` | сами команды (~30 штук) + реестр пользовательских команд |
| `.../AgentBridge/HttpIo.cs` | разбор HTTP без `http.sys` и прав администратора |
| `.../AgentBridge/Json.cs` | минимальный JSON-парсер/сериализатор |
| `.../AgentBridge/BridgeLog.cs` | кольцевой буфер консоли Unity |
| `.../AgentBridge/BridgeMenu.cs` | меню `Tools > Agent Bridge` |
| `tools/unity.ps1` | клиент для запуска команд из PowerShell / терминала |
| `tools/check-csharp.ps1` | офлайн-проверка C# против сборок Unity (чтобы не ловить ошибки компиляции в редакторе) |

Код лежит в папке `Editor`, поэтому **в сборку игры не попадает** вообще.

---

## Как запускается

Сам, при открытии проекта: `[InitializeOnLoad]` поднимает сервер после каждой
перезагрузки домена (в том числе после компиляции и после выхода из Play Mode).

- Статус: `Library/AgentBridge/status.json`
- Меню: `Tools > Agent Bridge > Статус / Перезапустить / Остановить / Открыть папку снимков`
- Проверка из браузера: <http://127.0.0.1:8787/ping>

Если файлы моста изменились, а Unity их ещё не подхватила — команда `refresh`
переимпортирует ассеты изнутри редактора, без клика по окну.

---

## Команды

Запрос: `POST /cmd` с телом `{"cmd":"...","args":{...}}`.
Из PowerShell: `.\tools\unity.ps1 <команда> -ArgsJson '{...}'`.

### Чтение

| Команда | Аргументы | Что делает |
|---|---|---|
| `ping` | — | статус: сцена, Play Mode, компиляция, ошибки в консоли |
| `hierarchy` | `depth=6, root?, limit=2000` | дерево активной сцены |
| `find` | `name?, component?, path?, limit=100` | поиск объектов |
| `inspect` | `path`, `full=true` для всех полей | объект целиком: компоненты и их сериализованные поля |
| `get` | `path, component?, property` | прочитать одно поле |
| `log` | `since?, level='all'\|'error'\|'warning', count=50` | консоль Unity |
| `assets` | `filter='t:Object', folder?, type?, limit=200` | поиск ассетов |
| `scenes` | — | сцены проекта |
| `screenshot` | `width=1280, height=720, target='game'\|'scene', camera?` | PNG-снимок в `Library/AgentBridge/shots/` |

### Запись (всё через `Undo` — можно откатить Ctrl+Z)

| Команда | Аргументы |
|---|---|
| `create` | `name, parent?, primitive? (Cube/Sphere/Capsule/Cylinder/Plane/Quad), rect?, components[], position?, rotation?, scale?` |
| `add` | `path, component` |
| `set` | `path, component?, property, value` — векторы `[x,y,z]`, цвета `[r,g,b,a]` или `#RRGGBB`, enum'ы по имени, ссылки путём ассета или объекта |
| `transform` | `path, position?, rotation?, scale?, local?` |
| `parent` / `rename` / `setactive` / `delete` / `duplicate` | `path`, `parent`/`name`/`active` |
| `select` | `path` или `paths[]` |
| `undo` | — |

### Сцены, префабы, редактор

| Команда | Аргументы |
|---|---|
| `open` | `scene, additive=false, saveFirst=true` |
| `save` | `path?` |
| `newscene` | `name?, defaultObjects=true` |
| `prefab` | `path, prefabPath` |
| `instantiate` | `prefabPath, parent?, position?` |
| `menu` | `path` — выполнить любой пункт меню Unity |
| `rect` | `path, stretch?` или `anchorMin?, anchorMax?, anchoredPosition?, sizeDelta?, pivot?` — вёрстка UI |
| `sibling` | `path, index` / `first` / `last` — порядок отрисовки в родителе |
| `importimage` | `path, type='sprite'\|'texture', compression='none'\|'normal'\|'high', maxSize?, border=[l,b,r,t]` — импорт PNG, 9-slice |
| `tmpfont` | `ttf, out, sampling=90, atlas=1024` — создать динамический TMP-шрифт с кириллицей |
| `play` / `stop` / `pause` | — |
| `refresh` / `compile` | — |
| `batch` | `commands:[{cmd,args}], stopOnError=true` |

### Своя команда

Добавь `.cs` файл в `Assets/Editor` — Unity скомпилирует, команда появится сразу:

```csharp
using System.Collections.Generic;
using AgentBridge;

internal static class MyCommands
{
    [AgentCommand("spawn_taxi")]
    private static object SpawnTaxi(Dictionary<string, object> args)
    {
        var go = new UnityEngine.GameObject("Taxi");
        return new Dictionary<string, object> { { "path", go.name } };
    }
}
```

---

## Что проверено на живом редакторе

- `ping`, `hierarchy`, `find`, `inspect`, `scenes`, `log` — читают реальную сцену `Menu`;
- `create` куба + `add` Rigidbody + `set` размера коллайдера — объект появился в сцене;
- `screenshot` — HDRP-кадр 960×540, куб видно на снимке (значит, рендер подтверждён визуально);
- `delete` и `undo` — объект удаляется и откатывается;
- `play` → мост пережил перезагрузку домена и показал `isPlaying=true` → `stop` → снова `false`;
- `refresh` — перекомпиляция и перезапуск моста без клика по окну Unity.

---

## Ограничения

- Работает только когда редактор запущен и открыт этот проект.
- Пока Unity компилирует или показывает модальное окно, команды висят до 120 с и падают по таймауту.
- `play`/`stop`/`refresh`/`compile` отвечают сразу, а действие выполняют через ~0.4 с (иначе ответ терялся бы при перезагрузке домена).
- Ссылки на ассеты (`m_Materials` и т.п.) через `set` не ставятся — это массивы; скажи, если понадобится.

## Если не отвечает

1. `Tools > Agent Bridge > Статус` — видно, работает ли мост и на каком порту.
2. Порт занят другой программой — поменяй: `Tools > Agent Bridge > Остановить`, затем поправь `Port` в `BridgeServer.cs` (или `EditorPrefs` ключ `AgentBridge.Port`).
3. Редактор в фокусе не нужен — команда `refresh` подхватывает изменения без клика.

## Выключить

`Tools > Agent Bridge > Остановить` — до перезагрузки домена.
Совсем — удалить папку `Assets/Editor/AgentBridge` и `tools/unity.ps1`.
