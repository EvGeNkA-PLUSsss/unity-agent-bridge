# Unity Agent Bridge

A tiny local HTTP bridge that lets an **AI agent** (or any script) drive the **Unity Editor**:
read the scene hierarchy, inspect serialized fields, create and modify objects and components,
read the console, take screenshots, and enter/exit Play Mode.

Built because MCP servers were overkill for the job: it is plain C# inside the editor plus a
PowerShell client, with zero external dependencies.

- **Editor-only** — lives in `Assets/Editor`, never ships in a build.
- **Localhost-only** — binds `127.0.0.1:8787`, no authentication. Never expose it to a network.
- **Undoable** — every mutation goes through `Undo`, so `Ctrl+Z` reverts whatever the agent did.
- **No packages** — raw `TcpListener` + a minimal JSON parser; no MCP, no Python, no NuGet.

## How it works

```
agent / script  →  tools/unity.ps1  →  HTTP POST 127.0.0.1:8787
                →  BridgeServer (background thread)
                →  work queue  →  EditorApplication.update (main thread)
                →  Unity API (scenes, assets, components)  →  JSON response
```

Three decisions that make it behave like a human operator:

1. **Everything runs on the main thread.** The Unity API is not thread-safe, so the network
   thread only parses a request and enqueues a task; `EditorApplication.update` executes it and
   hands the result back.
2. **Everything is undoable.** Mutations go through `Undo.RegisterCreatedObjectUndo`,
   `Undo.RecordObject`, `Undo.DestroyObjectImmediate`.
3. **It survives domain reloads.** The server is recreated by `[InitializeOnLoad]`, closes its
   socket in `AssemblyReloadEvents.beforeAssemblyReload`, and commands that trigger a reload
   (`refresh`, `play`, `stop`) schedule their action with a delay so the HTTP response is
   delivered before the reload.

## Install

1. Copy `UnityPackage/Assets/Editor/AgentBridge` into your project's `Assets/Editor/`.
2. Unity recompiles and the bridge starts by itself.
3. Verify: `http://127.0.0.1:8787/ping` in a browser, or `Tools → Agent Bridge → Статус`.

The bridge is written for **Unity 2022.3 LTS**. The `exposure`, `volumeset` and
volume-profile commands require **HDRP**; everything else is render-pipeline agnostic.

## Client

```powershell
.\tools\unity.ps1 ping
.\tools\unity.ps1 hierarchy -ArgsJson '{"depth":3}'
.\tools\unity.ps1 inspect  -ArgsJson '{"path":"Main Camera"}'
.\tools\unity.ps1 create   -ArgsJson '{"name":"Cube","primitive":"Cube","position":[0,1,0]}'
.\tools\unity.ps1 set      -ArgsJson '{"path":"Cube","component":"BoxCollider","property":"m_Size","value":[2,2,2]}'
.\tools\unity.ps1 screenshot -ArgsJson '{"width":1920,"height":1080}'
```

Protocol: `POST /cmd` with `{"cmd":"...","args":{...}}`. Auxiliary endpoints: `/ping`, `/log`,
`/help`. The response is always `{"ok":true,"data":...}` or `{"ok":false,"error":"..."}`.

## Commands

| Group | Commands |
|---|---|
| Read | `ping`, `hierarchy`, `find`, `inspect`, `get`, `bounds`, `log`, `assets`, `scenes`, `volume` |
| Write | `create`, `add`, `set`, `transform`, `rect`, `sibling`, `parent`, `rename`, `setactive`, `delete`, `duplicate`, `undo` |
| Scenes / prefabs | `open`, `save`, `newscene`, `prefab`, `instantiate` |
| Editor | `play`, `stop`, `pause`, `menu`, `refresh`, `compile`, `batch` |
| Assets / UI / HDRP | `importimage`, `tmpfont`, `exposure`, `volumeset` |

`set` works through `SerializedObject`, so it accepts vectors, colors, enums by name, and object
references by asset path. `batch` runs a list of commands in one request.

### Adding your own command

```csharp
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

## Limitations

- A modal dialog in the editor blocks commands until the 120 s timeout.
- Play Mode forbids `Undo`-based mutations — commands fail with *"This cannot be used during play mode"*.
- The port is hard-coded; change `DefaultPort` in `BridgeServer.cs` to move it.
- Re-importing a PNG creates a new Sprite asset, so an `Image` reference to it must be re-assigned
  after `importimage`.
- Screenshots render the camera into a `RenderTexture`; Screen Space UI alpha does not composite
  exactly like the Game view, so for pixel-accurate UI checks capture the Game view window.

## Repository layout

```
UnityPackage/Assets/Editor/AgentBridge/   the bridge (copy into your project)
tools/unity.ps1                           PowerShell client
docs/UNITY-BRIDGE.ru.md                   detailed guide (Russian)
```

Code comments and the detailed guide are in Russian — the bridge was written for a Russian-language
project. Contributions / translations are welcome.

## License

MIT — see [LICENSE](LICENSE).
