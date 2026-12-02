using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace AgentBridge
{
    /// <summary>
    /// Отмечает статический метод как команду моста.
    /// Метод должен принимать Dictionary&lt;string, object&gt; (аргументы) и возвращать object.
    /// Своя команда = один .cs файл в Assets/Editor, Unity сама его скомпилирует.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
    internal sealed class AgentCommandAttribute : Attribute
    {
        public readonly string Name;

        public AgentCommandAttribute(string name)
        {
            Name = name;
        }
    }

    internal static class BridgeCommands
    {
        private delegate object Handler(Dictionary<string, object> args);

        private static readonly Dictionary<string, Handler> Handlers =
            new Dictionary<string, Handler>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> Help =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        internal static object Execute(string name, Dictionary<string, object> args)
        {
            Handler handler;
            if (!Handlers.TryGetValue(name, out handler))
            {
                throw new Exception("Неизвестная команда '" + name + "'. Доступно: " + string.Join(", ", SortedNames()));
            }
            return handler(args ?? new Dictionary<string, object>());
        }

        internal static List<object> DescribeAll()
        {
            var result = new List<object>();
            foreach (string name in SortedNames())
            {
                var item = new Dictionary<string, object>();
                item["name"] = name;
                item["help"] = Help[name];
                result.Add(item);
            }
            return result;
        }

        private static List<string> SortedNames()
        {
            var names = new List<string>(Handlers.Keys);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        // =====================================================================
        //  Регистрация
        // =====================================================================

        static BridgeCommands()
        {
            Register("ping", CmdPing, "свежий статус редактора (сцена, play mode, компиляция, ошибки)");

            Register("hierarchy", CmdHierarchy, "дерево активной сцены: {depth=6, root?, limit=2000}");
            Register("find", CmdFind, "поиск объектов: {name?, component?, path?, limit=100}");
            Register("inspect", CmdInspect, "подробно про объект: {path|instanceId}");
            Register("select", CmdSelect, "выделить объект(ы) в редакторе: {path|paths[]}");

            Register("create", CmdCreate, "создать объект: {name, parent?, primitive?, rect?, components[], position?, rotation?, scale?}");
            Register("add", CmdAdd, "добавить компонент: {path, component}");
            Register("set", CmdSet, "изменить сериализованное поле: {path, component?, property, value}");
            Register("get", CmdGet, "прочитать поле: {path, component?, property}");
            Register("transform", CmdTransform, "позиция/поворот/масштаб: {path, position?, rotation?, scale?, local?}");
            Register("parent", CmdParent, "сменить родителя: {path, parent, keepWorld?}");
            Register("rename", CmdRename, "переименовать: {path, name}");
            Register("setactive", CmdSetActive, "вкл/выкл объект: {path, active}");
            Register("delete", CmdDelete, "удалить объект: {path}");
            Register("duplicate", CmdDuplicate, "дублировать объект: {path}");

            Register("screenshot", CmdScreenshot, "снимок камеры в PNG: {width=1280, height=720, target='game'|'scene', camera?}");
            Register("log", CmdLog, "консоль Unity: {since?, level='all'|'error'|'warning', count=50}");
            Register("clearlog", CmdClearLog, "очистить консоль");

            Register("open", CmdOpen, "открыть сцену: {scene, additive=false, saveFirst=true}");
            Register("save", CmdSave, "сохранить активную сцену: {path?}");
            Register("newscene", CmdNewScene, "новая сцена: {name?, defaultObjects=true}");
            Register("scenes", CmdScenes, "список сцен проекта");
            Register("assets", CmdAssets, "поиск ассетов: {filter='t:Object', folder?, type?, limit=200}");
            Register("importimage", CmdImportImage, "настройки импорта PNG: {path, type='sprite'|'texture', compression='none'|'normal'|'high', maxSize=2048, wrap='clamp'|'repeat', filter='bilinear'|'point', border=[l,b,r,t]}");
            Register("volume", CmdVolume, "оверрайды Volume Profile: {path}");
            Register("exposure", CmdExposure, "экспозиция HDRP: {profile?, mode='Fixed'|'Automatic', value?}");
            Register("volumeset", CmdVolumeSet, "оверрайд Volume Profile: {path, type, property?, value?} (без property — список полей)");
            Register("bounds", CmdBounds, "габариты объекта по рендерерам: {path}");
            Register("tmpfont", CmdTmpFont, "создать динамический TMP-шрифт из TTF (кириллица): {ttf, out, sampling=90, atlas=1024}");
            Register("sibling", CmdSibling, "порядок отрисовки в родителе: {path, index} | {path, first:true} | {path, last:true}");
            Register("rect", CmdRect, "RectTransform: {path, stretch?|anchorMin?, anchorMax?, anchoredPosition?, sizeDelta?, pivot?, offsetMin?, offsetMax?}");

            Register("menu", CmdMenu, "выполнить пункт меню Unity: {path}");
            Register("play", CmdPlay, "войти в Play Mode (с задержкой, домен перезагрузится)");
            Register("stop", CmdStop, "выйти из Play Mode");
            Register("pause", CmdPause, "пауза Play Mode: {value?}");
            Register("refresh", CmdRefresh, "переимпортировать ассеты (после этого компиляция)");
            Register("compile", CmdCompile, "принудительно перекомпилировать скрипты");

            Register("prefab", CmdPrefab, "сохранить объект как префаб: {path, prefabPath}");
            Register("instantiate", CmdInstantiate, "инстанс префаба: {prefabPath, parent?, position?}");
            Register("undo", CmdUndo, "отменить последнее действие");

            Register("batch", CmdBatch, "несколько команд подряд: {commands:[{cmd,args}], stopOnError=true}");

            LoadCustomCommands();
        }

        private static void Register(string name, Handler handler, string help)
        {
            Handlers[name] = handler;
            Help[name] = help;
        }

        private static void LoadCustomCommands()
        {
            Assembly[] assemblies;
            try
            {
                assemblies = AppDomain.CurrentDomain.GetAssemblies();
            }
            catch
            {
                return;
            }

            foreach (Assembly assembly in assemblies)
            {
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch
                {
                    continue;
                }

                foreach (Type type in types)
                {
                    MethodInfo[] methods;
                    try
                    {
                        methods = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    }
                    catch
                    {
                        continue;
                    }

                    foreach (MethodInfo method in methods)
                    {
                        object[] attributes;
                        try
                        {
                            attributes = method.GetCustomAttributes(typeof(AgentCommandAttribute), false);
                        }
                        catch
                        {
                            continue;
                        }

                        if (attributes.Length == 0) continue;
                        MethodInfo captured = method;
                        foreach (AgentCommandAttribute attribute in attributes)
                        {
                            Register(attribute.Name, delegate(Dictionary<string, object> a)
                            {
                                ParameterInfo[] parameters = captured.GetParameters();
                                object[] callArgs = parameters.Length == 0 ? new object[0] : new object[] { a };
                                return captured.Invoke(null, callArgs);
                            }, "пользовательская команда " + type.Name + "." + method.Name);
                        }
                    }
                }
            }
        }

        // =====================================================================
        //  Статус и консоль
        // =====================================================================

        private static object CmdPing(Dictionary<string, object> args)
        {
            return BridgeServer.StatusInfo();
        }

        private static object CmdLog(Dictionary<string, object> args)
        {
            long since = (long)Json.Num(args, "since", 0);
            string level = Json.Str(args, "level", "all");
            int count = Json.Int(args, "count", 50);
            var result = new Dictionary<string, object>();
            result["entries"] = BridgeLog.Snapshot(since, level, count);
            result["lastSeq"] = BridgeLog.CurrentSeq;
            result["errorCount"] = BridgeLog.CountErrors();
            return result;
        }

        private static object CmdClearLog(Dictionary<string, object> args)
        {
            BridgeLog.Clear();
            return new Dictionary<string, object> { { "cleared", true }, { "lastSeq", BridgeLog.CurrentSeq } };
        }

        // =====================================================================
        //  Иерархия и инспекция
        // =====================================================================

        private static object CmdHierarchy(Dictionary<string, object> args)
        {
            int depth = Json.Int(args, "depth", 6);
            int limit = Json.Int(args, "limit", 2000);
            bool includeInactive = Json.Bool(args, "includeInactive", true);
            int budget = limit;

            var roots = new List<object>();
            var result = new Dictionary<string, object>();

            string rootPath = Json.Str(args, "root");
            if (!string.IsNullOrEmpty(rootPath))
            {
                GameObject root = ResolveGameObjectByPath(rootPath);
                if (root == null) throw new Exception("Объект не найден: " + rootPath);
                roots.Add(BuildNode(root.transform, 0, depth, ref budget));
            }
            else
            {
                Scene scene = SceneManager.GetActiveScene();
                foreach (GameObject go in scene.GetRootGameObjects())
                {
                    if (budget <= 0) break;
                    if (!includeInactive && !go.activeInHierarchy) continue;
                    roots.Add(BuildNode(go.transform, 0, depth, ref budget));
                }
                result["scene"] = scene.name;
                result["scenePath"] = scene.path;
            }

            result["roots"] = roots;
            result["truncated"] = budget <= 0;
            return result;
        }

        private static Dictionary<string, object> BuildNode(Transform transform, int level, int maxDepth, ref int budget)
        {
            budget--;
            GameObject go = transform.gameObject;
            var node = new Dictionary<string, object>();
            node["name"] = go.name;
            node["path"] = PathOf(transform);
            node["instanceId"] = go.GetInstanceID();
            node["active"] = go.activeSelf;

            var components = new List<object>();
            foreach (Component component in go.GetComponents<Component>())
            {
                components.Add(component == null ? "<missing>" : component.GetType().Name);
            }
            node["components"] = components;

            if (transform.childCount == 0) return node;

            if (level + 1 > maxDepth || budget <= 0)
            {
                node["childCount"] = transform.childCount;
                return node;
            }

            var children = new List<object>();
            for (int i = 0; i < transform.childCount; i++)
            {
                if (budget <= 0) break;
                children.Add(BuildNode(transform.GetChild(i), level + 1, maxDepth, ref budget));
            }
            node["children"] = children;
            return node;
        }

        private static object CmdFind(Dictionary<string, object> args)
        {
            string name = Json.Str(args, "name");
            string component = Json.Str(args, "component");
            string pathQuery = Json.Str(args, "path");
            int limit = Json.Int(args, "limit", 100);

            Type componentType = null;
            if (!string.IsNullOrEmpty(component))
            {
                componentType = FindComponentType(component);
                if (componentType == null) throw new Exception("Тип компонента не найден: " + component);
            }

            var items = new List<object>();
            foreach (Transform transform in Object.FindObjectsOfType<Transform>(true))
            {
                GameObject go = transform.gameObject;
                if (!go.scene.IsValid() || !go.scene.isLoaded) continue;
                if (!string.IsNullOrEmpty(name) && go.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;

                string fullPath = PathOf(transform);
                if (!string.IsNullOrEmpty(pathQuery) && fullPath.IndexOf(pathQuery, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (componentType != null && go.GetComponent(componentType) == null) continue;

                items.Add(new Dictionary<string, object>
                {
                    { "name", go.name },
                    { "path", fullPath },
                    { "instanceId", go.GetInstanceID() },
                    { "active", go.activeSelf }
                });
                if (items.Count >= limit) break;
            }

            return new Dictionary<string, object> { { "count", items.Count }, { "items", items } };
        }

        private static object CmdInspect(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            return DescribeObject(go);
        }

        private static object CmdSelect(Dictionary<string, object> args)
        {
            var paths = Json.AsList(Json.Get(args, "paths"));
            var selected = new List<GameObject>();
            if (paths != null)
            {
                foreach (object item in paths)
                {
                    GameObject go = ResolveGameObjectByPath(Convert.ToString(item, CultureInfo.InvariantCulture));
                    if (go != null) selected.Add(go);
                }
            }
            else
            {
                GameObject go = ResolveGameObject(args);
                selected.Add(go);
            }

            Selection.objects = selected.ToArray();
            if (selected.Count == 1) Selection.activeGameObject = selected[0];
            return new Dictionary<string, object>
            {
                { "selected", PathOfList(selected) }
            };
        }

        private static object CmdGet(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            string componentName = Json.Str(args, "component");
            string propertyPath = Json.Str(args, "property") ?? throw new Exception("Нужен параметр property");

            SerializedObject so = BuildSerializedObject(go, componentName);
            SerializedProperty property = so.FindProperty(propertyPath);
            if (property == null) throw new Exception("Поле не найдено: " + propertyPath);

            return new Dictionary<string, object>
            {
                { "path", PathOf(go.transform) },
                { "component", componentName },
                { "property", propertyPath },
                { "type", property.propertyType.ToString() },
                { "value", ReadPropertyValue(property) }
            };
        }

        private static object CmdSet(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            string componentName = Json.Str(args, "component");
            string propertyPath = Json.Str(args, "property") ?? throw new Exception("Нужен параметр property");
            if (!args.ContainsKey("value")) throw new Exception("Нужен параметр value");

            SerializedObject so = BuildSerializedObject(go, componentName);
            SerializedProperty property = so.FindProperty(propertyPath);
            if (property == null)
            {
                throw new Exception("Поле не найдено: " + propertyPath + ". Посмотри имена через inspect (\"component\": \"" + (componentName ?? "<GameObject>") + "\")");
            }

            Undo.RecordObject(so.targetObject, "Agent Bridge: " + propertyPath);
            ApplyPropertyValue(property, Json.Get(args, "value"));
            so.ApplyModifiedPropertiesWithoutUndo();
            MarkDirty(go);

            return new Dictionary<string, object>
            {
                { "path", PathOf(go.transform) },
                { "property", propertyPath },
                { "value", ReadPropertyValue(property) }
            };
        }

        private static SerializedObject BuildSerializedObject(GameObject go, string componentName)
        {
            if (string.IsNullOrEmpty(componentName)) return new SerializedObject(go);
            Component component = GetComponentOn(go, componentName);
            if (component == null)
            {
                throw new Exception("На объекте " + PathOf(go.transform) + " нет компонента " + componentName);
            }
            return new SerializedObject(component);
        }

        // =====================================================================
        //  Создание и правка объектов
        // =====================================================================

        private static object CmdCreate(Dictionary<string, object> args)
        {
            string name = Json.Str(args, "name", "GameObject");
            string primitiveText = Json.Str(args, "primitive");
            bool rect = Json.Bool(args, "rect", false);
            GameObject parent = ResolveGameObject(args, "parent", false);

            GameObject go;
            if (!string.IsNullOrEmpty(primitiveText))
            {
                PrimitiveType type = ParsePrimitive(primitiveText);
                go = GameObject.CreatePrimitive(type);
                go.name = name;
            }
            else if (rect)
            {
                go = new GameObject(name, typeof(RectTransform));
            }
            else
            {
                go = new GameObject(name);
            }

            var components = Json.AsList(Json.Get(args, "components"));
            if (components != null)
            {
                foreach (object item in components)
                {
                    string typeName = Convert.ToString(item, CultureInfo.InvariantCulture);
                    if (string.IsNullOrEmpty(typeName)) continue;
                    if (string.Equals(typeName, "Transform", StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(typeName, "RectTransform", StringComparison.OrdinalIgnoreCase)) continue;
                    Type type = FindComponentType(typeName);
                    if (type == null) throw new Exception("Тип компонента не найден: " + typeName);
                    go.AddComponent(type);
                }
            }

            if (parent != null)
            {
                go.transform.SetParent(parent.transform, Json.Bool(args, "keepWorld", false));
            }

            ApplyTransform(go.transform, args);
            Undo.RegisterCreatedObjectUndo(go, "Agent Bridge: создать " + name);
            markDirtySafe(go);
            Selection.activeGameObject = go;
            return DescribeByMode(go, args);
        }

        private static void markDirtySafe(GameObject go)
        {
            MarkDirty(go);
        }

        private static object CmdAdd(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            string typeName = Json.Str(args, "component") ?? throw new Exception("Нужен параметр component");
            Type type = FindComponentType(typeName);
            if (type == null) throw new Exception("Тип компонента не найден: " + typeName);
            if (type == typeof(Transform)) throw new Exception("Transform уже есть у любого объекта");
            if (type == typeof(RectTransform))
            {
                if (go.GetComponent<RectTransform>() != null) return DescribeObject(go);
                throw new Exception("RectTransform нельзя добавить к объекту с Transform — создай объект с \"rect\": true");
            }

            Component existing = go.GetComponent(type);
            if (existing != null && !AllowsMultiple(type))
            {
                return new Dictionary<string, object>
                {
                    { "already", true },
                    { "type", type.Name },
                    { "instanceId", existing.GetInstanceID() }
                };
            }

            Component added = Undo.AddComponent(go, type);
            MarkDirty(go);
            return new Dictionary<string, object>
            {
                { "added", type.FullName },
                { "path", PathOf(go.transform) },
                { "instanceId", added != null ? added.GetInstanceID() : 0 }
            };
        }

        private static bool AllowsMultiple(Type type)
        {
            object[] attributes = type.GetCustomAttributes(typeof(DisallowMultipleComponent), true);
            return attributes.Length == 0;
        }

        private static object CmdTransform(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            ApplyTransform(go.transform, args);
            MarkDirty(go);
            Transform t = go.transform;
            return new Dictionary<string, object>
            {
                { "path", PathOf(t) },
                { "position", Vector3ToList(t.position) },
                { "rotation", Vector3ToList(t.eulerAngles) },
                { "scale", Vector3ToList(t.localScale) }
            };
        }

        private static object CmdParent(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            string parentPath = Json.Str(args, "parent");
            GameObject parent = string.IsNullOrEmpty(parentPath) ? null : ResolveGameObjectByPath(parentPath);
            if (!string.IsNullOrEmpty(parentPath) && parent == null) throw new Exception("Родитель не найден: " + parentPath);
            if (parent == go) throw new Exception("Нельзя сделать объект родителем самого себя");

            bool keepWorld = Json.Bool(args, "keepWorld", true);
            Vector3 localPosition = go.transform.localPosition;
            Quaternion localRotation = go.transform.localRotation;
            Vector3 localScale = go.transform.localScale;

            Undo.SetTransformParent(go.transform, parent != null ? parent.transform : null, "Agent Bridge: родитель");
            if (!keepWorld)
            {
                go.transform.localPosition = localPosition;
                go.transform.localRotation = localRotation;
                go.transform.localScale = localScale;
            }

            MarkDirty(go);
            return new Dictionary<string, object>
            {
                { "path", PathOf(go.transform) },
                { "parent", parent != null ? PathOf(parent.transform) : null }
            };
        }

        private static object CmdRename(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            string name = Json.Str(args, "name") ?? throw new Exception("Нужен параметр name");
            Undo.RecordObject(go, "Agent Bridge: переименовать");
            go.name = name;
            MarkDirty(go);
            return new Dictionary<string, object> { { "path", PathOf(go.transform) } };
        }

        private static object CmdSetActive(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            bool active = Json.Bool(args, "active", true);
            Undo.RecordObject(go, "Agent Bridge: активность");
            go.SetActive(active);
            MarkDirty(go);
            return new Dictionary<string, object> { { "path", PathOf(go.transform) }, { "active", active } };
        }

        private static object CmdDelete(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            string path = PathOf(go.transform);
            Undo.DestroyObjectImmediate(go);
            return new Dictionary<string, object> { { "deleted", path } };
        }

        private static object CmdDuplicate(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            GameObject clone = Object.Instantiate(go, go.transform.parent);
            clone.name = go.name + " (копия)";
            Undo.RegisterCreatedObjectUndo(clone, "Agent Bridge: дубль");
            MarkDirty(clone);
            return DescribeByMode(clone, args);
        }

        private static object CmdUndo(Dictionary<string, object> args)
        {
            Undo.PerformUndo();
            return new Dictionary<string, object> { { "undone", true } };
        }

        // =====================================================================
        //  Сцены и ассеты
        // =====================================================================

        private static object CmdOpen(Dictionary<string, object> args)
        {
            if (EditorApplication.isPlaying) throw new Exception("Сейчас Play Mode — сначала stop");
            string sceneArg = Json.Str(args, "scene") ?? throw new Exception("Нужен параметр scene");
            string assetPath = ResolveScenePath(sceneArg);
            bool additive = Json.Bool(args, "additive", false);
            bool saveFirst = Json.Bool(args, "saveFirst", true);

            if (!additive && saveFirst)
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene scene = SceneManager.GetSceneAt(i);
                    if (!scene.isDirty) continue;
                    if (string.IsNullOrEmpty(scene.path))
                    {
                        throw new Exception("Есть несохранённая сцена без пути — Unity покажет модальный диалог и мост зависнет. Сохрани её вручную.");
                    }
                    EditorSceneManager.SaveScene(scene);
                }
            }

            Scene opened = EditorSceneManager.OpenScene(assetPath, additive ? OpenSceneMode.Additive : OpenSceneMode.Single);
            return new Dictionary<string, object>
            {
                { "opened", opened.path },
                { "name", opened.name },
                { "additive", additive }
            };
        }

        private static object CmdSave(Dictionary<string, object> args)
        {
            Scene scene = SceneManager.GetActiveScene();
            string targetPath = Json.Str(args, "path");
            bool saved;
            if (!string.IsNullOrEmpty(targetPath))
            {
                EnsureAssetFolder(System.IO.Path.GetDirectoryName(targetPath).Replace('\\', '/'));
                saved = EditorSceneManager.SaveScene(scene, targetPath);
            }
            else
            {
                saved = EditorSceneManager.SaveScene(scene);
            }
            AssetDatabase.SaveAssets();
            Scene active = SceneManager.GetActiveScene();
            return new Dictionary<string, object>
            {
                { "saved", saved },
                { "scene", active.path },
                { "dirty", active.isDirty }
            };
        }

        private static object CmdNewScene(Dictionary<string, object> args)
        {
            if (EditorApplication.isPlaying) throw new Exception("Сейчас Play Mode — сначала stop");
            int count = SceneManager.sceneCount;
            for (int i = 0; i < count; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isDirty && string.IsNullOrEmpty(scene.path))
                {
                    throw new Exception("Есть несохранённая сцена без пути — сохрани вручную, иначе будет модальный диалог");
                }
            }
            EditorSceneManager.SaveOpenScenes();

            string name = Json.Str(args, "name", "New Scene");
            bool defaultObjects = Json.Bool(args, "defaultObjects", true);
            Scene created = EditorSceneManager.NewScene(
                defaultObjects ? NewSceneSetup.DefaultGameObjects : NewSceneSetup.EmptyScene,
                NewSceneMode.Single);
            return new Dictionary<string, object>
            {
                { "created", created.name },
                { "path", created.path },
                { "requestedName", name }
            };
        }

        private static object CmdImportImage(Dictionary<string, object> args)
        {
            string path = Json.Str(args, "path") ?? throw new Exception("Нужен параметр path, например \"Assets/Art/UI/glow.png\"");
            if (AssetImporter.GetAtPath(path) == null)
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) throw new Exception("Это не изображение или его нет в AssetDatabase: " + path);

            string type = Json.Str(args, "type", "sprite");
            bool asSprite = !string.Equals(type, "texture", StringComparison.OrdinalIgnoreCase);
            importer.textureType = asSprite ? TextureImporterType.Sprite : TextureImporterType.Default;
            if (asSprite)
            {
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
            }

            string compression = Json.Str(args, "compression", "none");
            if (string.Equals(compression, "none", StringComparison.OrdinalIgnoreCase)) importer.textureCompression = TextureImporterCompression.Uncompressed;
            else if (string.Equals(compression, "high", StringComparison.OrdinalIgnoreCase)) importer.textureCompression = TextureImporterCompression.CompressedHQ;
            else importer.textureCompression = TextureImporterCompression.Compressed;

            string wrap = Json.Str(args, "wrap", "clamp");
            importer.wrapMode = string.Equals(wrap, "repeat", StringComparison.OrdinalIgnoreCase) ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;

            string filter = Json.Str(args, "filter", "bilinear");
            importer.filterMode = string.Equals(filter, "point", StringComparison.OrdinalIgnoreCase) ? FilterMode.Point : FilterMode.Bilinear;

            importer.maxTextureSize = Json.Int(args, "maxSize", 2048);
            importer.sRGBTexture = true;

            // 9-slice: границы в пикселях [left, bottom, right, top] — для скруглённых кнопок.
            if (asSprite && Json.Has(args, "border"))
            {
                List<double> border = Json.Numbers(Json.Get(args, "border"));
                if (border.Count >= 4)
                {
                    importer.spriteBorder = new Vector4((float)border[0], (float)border[1], (float)border[2], (float)border[3]);
                }
            }

            importer.SaveAndReimport();

            Object asset = AssetDatabase.LoadAssetAtPath<Object>(path);
            return new Dictionary<string, object>
            {
                { "path", path },
                { "type", importer.textureType.ToString() },
                { "assetType", asset != null ? asset.GetType().Name : "null" },
                { "imported", asset != null }
            };
        }

        private static object CmdVolume(Dictionary<string, object> args)
        {
            string path = Json.Str(args, "path") ?? throw new Exception("Нужен параметр path к Volume Profile");
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null) throw new Exception("Volume Profile не найден: " + path);

            var items = new List<object>();
            if (profile.components != null)
            {
                foreach (VolumeComponent component in profile.components)
                {
                    if (component == null) continue;
                    var item = new Dictionary<string, object>();
                    item["type"] = component.GetType().Name;
                    item["active"] = component.active;
                    items.Add(item);
                }
            }
            return new Dictionary<string, object>
            {
                { "path", path },
                { "count", items.Count },
                { "components", items }
            };
        }

        private static object CmdExposure(Dictionary<string, object> args)
        {
            string path = Json.Str(args, "profile", "Assets/Scanes/Menu/Global Volume Profile.asset");
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null) throw new Exception("Volume Profile не найден: " + path);

            Exposure exposure;
            if (!profile.TryGet<Exposure>(out exposure))
            {
                exposure = profile.Add<Exposure>(true);
                if (exposure == null) throw new Exception("Не удалось добавить Exposure в профиль");
            }

            string mode = Json.Str(args, "mode", "Fixed");
            bool automatic = string.Equals(mode, "Automatic", StringComparison.OrdinalIgnoreCase);
            exposure.mode.overrideState = true;
            exposure.mode.value = automatic ? ExposureMode.Automatic : ExposureMode.Fixed;

            if (Json.Has(args, "value"))
            {
                exposure.fixedExposure.overrideState = true;
                exposure.fixedExposure.value = (float)Json.Num(args, "value", 12);
            }

            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return new Dictionary<string, object>
            {
                { "profile", path },
                { "mode", exposure.mode.value.ToString() },
                { "fixedExposure", exposure.fixedExposure.value },
                { "overridden", exposure.mode.overrideState }
            };
        }
        private static object CmdVolumeSet(Dictionary<string, object> args)
        {
            string path = Json.Str(args, "path") ?? throw new Exception("Нужен параметр path к Volume Profile");
            string typeName = Json.Str(args, "type") ?? throw new Exception("Нужен параметр type, например PhysicallyBasedSky");
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
            if (profile == null) throw new Exception("Volume Profile не найден: " + path);

            VolumeComponent target = null;
            if (profile.components != null)
            {
                foreach (VolumeComponent component in profile.components)
                {
                    if (component == null) continue;
                    if (string.Equals(component.GetType().Name, typeName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(component.GetType().FullName, typeName, StringComparison.OrdinalIgnoreCase))
                    {
                        target = component;
                        break;
                    }
                }
            }
            if (target == null) throw new Exception("В профиле нет оверрайда " + typeName);

            var serialized = new SerializedObject(target);
            string propertyPath = Json.Str(args, "property");
            if (string.IsNullOrEmpty(propertyPath))
            {
                var list = new List<object>();
                SerializedProperty iterator = serialized.GetIterator();
                if (iterator.NextVisible(true))
                {
                    do
                    {
                        if (iterator.depth > 0) continue;
                        var item = new Dictionary<string, object>();
                        item["name"] = iterator.name;
                        item["type"] = iterator.propertyType.ToString();
                        try { item["value"] = ReadPropertyValue(iterator); } catch { item["value"] = null; }
                        list.Add(item);
                    }
                    while (iterator.NextVisible(false));
                }
                return new Dictionary<string, object> { { "type", typeName }, { "properties", list } };
            }

            SerializedProperty property = serialized.FindProperty(propertyPath);
            if (property == null) throw new Exception("Поле не найдено: " + propertyPath);
            if (!args.ContainsKey("value")) throw new Exception("Нужен параметр value");
            ApplyPropertyValue(property, Json.Get(args, "value"));
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
            AssetDatabase.SaveAssets();
            return new Dictionary<string, object>
            {
                { "type", typeName },
                { "property", propertyPath },
                { "value", ReadPropertyValue(property) }
            };
        }
        private static object CmdBounds(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            Renderer[] renderers = go.GetComponentsInChildren<Renderer>(true);
            if (renderers == null || renderers.Length == 0) throw new Exception("У объекта нет рендереров: " + PathOf(go.transform));

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);

            return new Dictionary<string, object>
            {
                { "path", PathOf(go.transform) },
                { "renderers", renderers.Length },
                { "center", Vector3ToList(bounds.center) },
                { "size", Vector3ToList(bounds.size) },
                { "min", Vector3ToList(bounds.min) },
                { "max", Vector3ToList(bounds.max) }
            };
        }
        private static object CmdTmpFont(Dictionary<string, object> args)
        {
            string ttfPath = Json.Str(args, "ttf") ?? throw new Exception("Нужен параметр ttf, например \"Assets/TextMesh Pro/Fonts/LiberationSans.ttf\"");
            string outPath = Json.Str(args, "out") ?? throw new Exception("Нужен параметр out, например \"Assets/Art/UI/Fonts/UI SDF.asset\"");

            var font = AssetDatabase.LoadAssetAtPath<Font>(ttfPath);
            if (font == null) throw new Exception("TTF не найден: " + ttfPath);

            int sampling = Json.Int(args, "sampling", 90);
            int atlas = Json.Int(args, "atlas", 1024);
            int padding = Json.Int(args, "padding", 9);

            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                font, sampling, padding, GlyphRenderMode.SDFAA, atlas, atlas, AtlasPopulationMode.Dynamic, true);
            if (fontAsset == null) throw new Exception("TMP_FontAsset.CreateFontAsset вернул null");

            EnsureAssetFolder(System.IO.Path.GetDirectoryName(outPath).Replace('\\', '/'));
            AssetDatabase.DeleteAsset(outPath);
            AssetDatabase.CreateAsset(fontAsset, outPath);

            string baseName = System.IO.Path.GetFileNameWithoutExtension(outPath);
            if (fontAsset.atlasTextures != null)
            {
                foreach (Texture2D atlasTexture in fontAsset.atlasTextures)
                {
                    if (atlasTexture == null) continue;
                    atlasTexture.name = baseName + " Atlas";
                    AssetDatabase.AddObjectToAsset(atlasTexture, fontAsset);
                }
            }
            if (fontAsset.material != null)
            {
                fontAsset.material.name = baseName + " Material";
                AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            }

            EditorUtility.SetDirty(fontAsset);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(outPath);

            return new Dictionary<string, object>
            {
                { "path", outPath },
                { "name", fontAsset.name },
                { "sampling", sampling },
                { "atlas", atlas },
                { "mode", fontAsset.atlasPopulationMode.ToString() },
                { "atlasTextures", fontAsset.atlasTextures != null ? fontAsset.atlasTextures.Length : 0 },
                { "characters", fontAsset.characterTable != null ? fontAsset.characterTable.Count : 0 }
            };
        }

        private static object CmdSibling(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            Transform transform = go.transform;
            Transform parent = transform.parent;
            int index;

            if (Json.Has(args, "index")) index = Json.Int(args, "index");
            else if (Json.Bool(args, "first", false)) index = 0;
            else index = parent != null ? parent.childCount - 1 : 0;

            Undo.RecordObject(transform, "Agent Bridge: порядок отрисовки");
            if (parent != null)
            {
                index = Mathf.Clamp(index, 0, parent.childCount - 1);
                transform.SetSiblingIndex(index);
            }
            MarkDirty(go);

            var result = new Dictionary<string, object>
            {
                { "path", PathOf(transform) },
                { "siblingIndex", transform.GetSiblingIndex() }
            };
            if (parent != null)
            {
                var order = new List<object>();
                for (int i = 0; i < parent.childCount; i++) order.Add(parent.GetChild(i).name);
                result["order"] = order;
            }
            return result;
        }

        private static object CmdRect(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            var rect = go.GetComponent<RectTransform>();
            if (rect == null) throw new Exception("У объекта нет RectTransform: " + PathOf(go.transform));

            Undo.RecordObject(rect, "Agent Bridge: rect");

            if (Json.Bool(args, "stretch", false))
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
            }
            if (Json.Has(args, "anchorMin")) rect.anchorMin = ToVector2(Json.Get(args, "anchorMin"));
            if (Json.Has(args, "anchorMax")) rect.anchorMax = ToVector2(Json.Get(args, "anchorMax"));
            if (Json.Has(args, "pivot")) rect.pivot = ToVector2(Json.Get(args, "pivot"));
            if (Json.Has(args, "anchoredPosition")) rect.anchoredPosition = ToVector2(Json.Get(args, "anchoredPosition"));
            if (Json.Has(args, "sizeDelta")) rect.sizeDelta = ToVector2(Json.Get(args, "sizeDelta"));
            if (Json.Has(args, "offsetMin")) rect.offsetMin = ToVector2(Json.Get(args, "offsetMin"));
            if (Json.Has(args, "offsetMax")) rect.offsetMax = ToVector2(Json.Get(args, "offsetMax"));
            if (Json.Has(args, "localScale")) rect.localScale = ToVector3(Json.Get(args, "localScale"));

            EditorUtility.SetDirty(rect);
            MarkDirty(go);

            return new Dictionary<string, object>
            {
                { "path", PathOf(go.transform) },
                { "anchorMin", new List<object> { rect.anchorMin.x, rect.anchorMin.y } },
                { "anchorMax", new List<object> { rect.anchorMax.x, rect.anchorMax.y } },
                { "anchoredPosition", new List<object> { rect.anchoredPosition.x, rect.anchoredPosition.y } },
                { "sizeDelta", new List<object> { rect.sizeDelta.x, rect.sizeDelta.y } },
                { "pivot", new List<object> { rect.pivot.x, rect.pivot.y } },
                { "rect", new List<object> { rect.rect.x, rect.rect.y, rect.rect.width, rect.rect.height } }
            };
        }

        private static object CmdScenes(Dictionary<string, object> args)
        {
            string[] guids = AssetDatabase.FindAssets("t:Scene");
            var items = new List<object>();
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.StartsWith("Assets/TextMesh Pro/", StringComparison.OrdinalIgnoreCase)) continue;
                if (path.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase)) continue;
                items.Add(path);
            }
            return new Dictionary<string, object> { { "count", items.Count }, { "scenes", items } };
        }

        private static object CmdAssets(Dictionary<string, object> args)
        {
            string filter = Json.Str(args, "filter", "t:Object");
            string type = Json.Str(args, "type");
            string folder = Json.Str(args, "folder");
            int limit = Json.Int(args, "limit", 200);

            if (!string.IsNullOrEmpty(type)) filter = "t:" + type;

            string[] guids = AssetDatabase.FindAssets(filter, string.IsNullOrEmpty(folder) ? null : new[] { folder });
            var items = new List<object>();
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Object asset = AssetDatabase.LoadAssetAtPath<Object>(path);
                items.Add(new Dictionary<string, object>
                {
                    { "path", path },
                    { "type", asset != null ? asset.GetType().Name : "?" },
                    { "guid", guid }
                });
                if (items.Count >= limit) break;
            }
            return new Dictionary<string, object> { { "count", items.Count }, { "items", items } };
        }

        // =====================================================================
        //  Редактор: меню, play mode, переимпорт
        // =====================================================================

        private static object CmdMenu(Dictionary<string, object> args)
        {
            string path = Json.Str(args, "path") ?? throw new Exception("Нужен параметр path, например \"GameObject/Create Empty\"");
            bool executed = EditorApplication.ExecuteMenuItem(path);
            if (!executed) throw new Exception("Пункт меню не найден или недоступен: " + path);
            return new Dictionary<string, object> { { "executed", path } };
        }

        private static object CmdPlay(Dictionary<string, object> args)
        {
            if (EditorApplication.isPlaying) return new Dictionary<string, object> { { "already", true } };
            Schedule(delegate { EditorApplication.isPlaying = true; }, 0.4);
            return new Dictionary<string, object>
            {
                { "scheduled", true },
                { "note", "через ~0.4с Unity войдёт в Play Mode; домен перезагрузится, мост поднимется сам" }
            };
        }

        private static object CmdStop(Dictionary<string, object> args)
        {
            if (!EditorApplication.isPlaying) return new Dictionary<string, object> { { "already", true } };
            Schedule(delegate { EditorApplication.isPlaying = false; }, 0.4);
            return new Dictionary<string, object> { { "scheduled", true } };
        }

        private static object CmdPause(Dictionary<string, object> args)
        {
            bool value = Json.Bool(args, "value", !EditorApplication.isPaused);
            EditorApplication.isPaused = value;
            return new Dictionary<string, object> { { "paused", EditorApplication.isPaused } };
        }

        private static object CmdRefresh(Dictionary<string, object> args)
        {
            EditorPrefs.SetInt("kAutoRefresh", 1);
            EditorPrefs.SetInt("kAutoRefreshMode", 1);
            Schedule(delegate { AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate); }, 0.3);
            return new Dictionary<string, object> { { "scheduled", true }, { "note", "ассеты переимпортируются, затем возможна перекомпиляция" } };
        }

        private static object CmdCompile(Dictionary<string, object> args)
        {
            Schedule(delegate
            {
                UnityEditor.Compilation.CompilationPipeline.RequestScriptCompilation();
            }, 0.3);
            return new Dictionary<string, object> { { "scheduled", true } };
        }

        // =====================================================================
        //  Префабы
        // =====================================================================

        private static object CmdPrefab(Dictionary<string, object> args)
        {
            GameObject go = ResolveGameObject(args);
            string prefabPath = Json.Str(args, "prefabPath") ?? throw new Exception("Нужен параметр prefabPath, например \"Assets/Prefabs/Car.prefab\"");
            EnsureAssetFolder(System.IO.Path.GetDirectoryName(prefabPath).Replace('\\', '/'));
            GameObject asset = PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            if (asset == null) throw new Exception("Не удалось сохранить префаб: " + prefabPath);
            return new Dictionary<string, object>
            {
                { "prefab", AssetDatabase.GetAssetPath(asset) },
                { "source", PathOf(go.transform) }
            };
        }

        private static object CmdInstantiate(Dictionary<string, object> args)
        {
            string prefabPath = Json.Str(args, "prefabPath") ?? throw new Exception("Нужен параметр prefabPath");
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (asset == null) throw new Exception("Префаб не найден: " + prefabPath);

            var instance = PrefabUtility.InstantiatePrefab(asset) as GameObject;
            if (instance == null) throw new Exception("Не удалось создать инстанс префаба");

            GameObject parent = ResolveGameObject(args, "parent", false);
            if (parent != null) instance.transform.SetParent(parent.transform, false);
            ApplyTransform(instance.transform, args);
            Undo.RegisterCreatedObjectUndo(instance, "Agent Bridge: префаб");
            MarkDirty(instance);
            return DescribeByMode(instance, args);
        }

        // =====================================================================
        //  Пакет команд и снимок экрана
        // =====================================================================

        private static object CmdBatch(Dictionary<string, object> args)
        {
            var commands = Json.AsList(Json.Get(args, "commands"));
            if (commands == null) throw new Exception("Нужен массив commands: [{\"cmd\":\"create\",\"args\":{...}}]");
            bool stopOnError = Json.Bool(args, "stopOnError", true);
            var results = new List<object>();

            foreach (object item in commands)
            {
                var entry = Json.AsDict(item);
                string cmd = Json.Str(entry, "cmd");
                var cmdArgs = Json.AsDict(Json.Get(entry, "args")) ?? new Dictionary<string, object>();
                try
                {
                    results.Add(new Dictionary<string, object>
                    {
                        { "cmd", cmd },
                        { "ok", true },
                        { "data", Execute(cmd, cmdArgs) }
                    });
                }
                catch (Exception e)
                {
                    results.Add(new Dictionary<string, object>
                    {
                        { "cmd", cmd },
                        { "ok", false },
                        { "error", e.Message }
                    });
                    if (stopOnError) return new Dictionary<string, object> { { "stopped", true }, { "results", results } };
                }
            }

            return new Dictionary<string, object> { { "results", results } };
        }

        /// <summary>Помечает все UI-элементы грязными и пересобирает батчи канваса.</summary>
        private static void RefreshCanvases()
        {
            try
            {
                foreach (Graphic graphic in Object.FindObjectsOfType<Graphic>(true))
                {
                    if (graphic != null) graphic.SetAllDirty();
                }
                Canvas.ForceUpdateCanvases();
            }
            catch
            {
                // пересборка — вспомогательный шаг
            }
        }

        private static object CmdScreenshot(Dictionary<string, object> args)
        {
            int width = Json.Int(args, "width", 1280);
            int height = Json.Int(args, "height", 720);
            string target = Json.Str(args, "target", "game");
            string cameraName = Json.Str(args, "camera");

            // UI-канвас кеширует батчи и не пересобирается для ручного рендера в RT:
            // без этого в кадр попадает устаревшая сетка (пропавшая подложка, старые цвета).
            if (Json.Bool(args, "refreshUi", true)) RefreshCanvases();

            Camera camera = null;
            if (!string.IsNullOrEmpty(cameraName))
            {
                foreach (Camera candidate in Resources.FindObjectsOfTypeAll<Camera>())
                {
                    if (candidate.name == cameraName && candidate.gameObject.scene.IsValid())
                    {
                        camera = candidate;
                        break;
                    }
                }
            }
            else if (string.Equals(target, "scene", StringComparison.OrdinalIgnoreCase))
            {
                if (SceneView.lastActiveSceneView != null) camera = SceneView.lastActiveSceneView.camera;
            }
            else
            {
                camera = Camera.main;
                if (camera == null)
                {
                    foreach (Camera candidate in Object.FindObjectsOfType<Camera>())
                    {
                        if (candidate.isActiveAndEnabled) { camera = candidate; break; }
                    }
                }
            }

            if (camera == null) throw new Exception("Камеру не нашёл — передай \"camera\": \"Имя камеры\"");

            RenderTexture renderTexture = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                camera.targetTexture = renderTexture;
                camera.Render();
                RenderTexture.active = renderTexture;

                var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                byte[] png = texture.EncodeToPNG();
                Object.DestroyImmediate(texture);

                string path = ScreenshotPath();
                File.WriteAllBytes(path, png);
                return new Dictionary<string, object>
                {
                    { "path", path },
                    { "width", width },
                    { "height", height },
                    { "camera", PathOf(camera.transform) },
                    { "bytes", png.Length }
                };
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(renderTexture);
            }
        }

        // =====================================================================
        //  Вспомогательное
        // =====================================================================

        internal static string PathOf(Transform transform)
        {
            if (transform == null) return null;
            var parts = new List<string>();
            Transform current = transform;
            while (current != null)
            {
                parts.Add(current.name);
                current = current.parent;
            }
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        private static List<object> PathOfList(List<GameObject> objects)
        {
            var paths = new List<object>();
            foreach (GameObject go in objects) paths.Add(PathOf(go.transform));
            return paths;
        }

        internal static GameObject ResolveGameObject(Dictionary<string, object> args, string key = "path", bool required = true)
        {
            GameObject go = null;
            if (Json.Has(args, "instanceId"))
            {
                go = EditorUtility.InstanceIDToObject(Json.Int(args, "instanceId")) as GameObject;
            }
            if (go == null)
            {
                string path = Json.Str(args, key);
                if (!string.IsNullOrEmpty(path)) go = ResolveGameObjectByPath(path);
            }
            if (go == null && required)
            {
                throw new Exception("Объект не найден: " + (Json.Str(args, key) ?? "(не передан " + key + ")"));
            }
            return go;
        }

        internal static GameObject ResolveGameObjectByPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string trimmed = path.Trim();
            if (trimmed.StartsWith("/", StringComparison.Ordinal)) trimmed = trimmed.Substring(1);
            string[] parts = trimmed.Split('/');
            if (parts.Length == 0) return null;

            GameObject current = null;
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (string.Equals(root.name, parts[0], StringComparison.Ordinal)) { current = root; break; }
            }
            if (current == null) return null;

            for (int i = 1; i < parts.Length; i++)
            {
                Transform child = current.transform.Find(parts[i]);
                if (child == null) return null;
                current = child.gameObject;
            }
            return current;
        }

        private static Component GetComponentOn(GameObject go, string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;
            foreach (Component component in go.GetComponents<Component>())
            {
                if (component == null) continue;
                Type type = component.GetType();
                if (string.Equals(type.Name, typeName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(type.FullName, typeName, StringComparison.OrdinalIgnoreCase))
                {
                    return component;
                }
            }
            return null;
        }

        internal static Type FindComponentType(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (Type type in TypeCache.GetTypesDerivedFrom<Component>())
            {
                if (type.IsAbstract || type.IsGenericTypeDefinition) continue;
                if (string.Equals(type.Name, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(type.FullName, name, StringComparison.OrdinalIgnoreCase))
                {
                    return type;
                }
            }
            return null;
        }

        private static PrimitiveType ParsePrimitive(string text)
        {
            switch (text.ToLowerInvariant())
            {
                case "cube": return PrimitiveType.Cube;
                case "sphere": return PrimitiveType.Sphere;
                case "capsule": return PrimitiveType.Capsule;
                case "cylinder": return PrimitiveType.Cylinder;
                case "plane": return PrimitiveType.Plane;
                case "quad": return PrimitiveType.Quad;
                default: throw new Exception("Неизвестный примитив: " + text + ". Есть: Cube, Sphere, Capsule, Cylinder, Plane, Quad");
            }
        }

        private static void ApplyTransform(Transform transform, Dictionary<string, object> args)
        {
            bool local = Json.Bool(args, "local", false);
            bool changed = false;
            Undo.RecordObject(transform, "Agent Bridge: трансформ");

            if (Json.Has(args, "position"))
            {
                Vector3 position = ToVector3(Json.Get(args, "position"));
                if (local) transform.localPosition = position; else transform.position = position;
                changed = true;
            }
            if (Json.Has(args, "rotation") || Json.Has(args, "euler"))
            {
                object raw = Json.Has(args, "euler") ? Json.Get(args, "euler") : Json.Get(args, "rotation");
                Quaternion rotation = Quaternion.Euler(ToVector3(raw));
                if (local) transform.localRotation = rotation; else transform.rotation = rotation;
                changed = true;
            }
            if (Json.Has(args, "scale"))
            {
                transform.localScale = ToVector3(Json.Get(args, "scale"));
                changed = true;
            }
            if (changed) EditorUtility.SetDirty(transform);
        }

        internal static Vector3 ToVector3(object value)
        {
            List<double> numbers = Json.Numbers(value);
            if (numbers.Count >= 3) return new Vector3((float)numbers[0], (float)numbers[1], (float)numbers[2]);
            if (numbers.Count == 1) return new Vector3((float)numbers[0], (float)numbers[0], (float)numbers[0]);
            throw new Exception("Вектор ожидается как [x,y,z] или {\"x\":..,\"y\":..,\"z\":..}");
        }

        private static Vector2 ToVector2(object value)
        {
            List<double> numbers = Json.Numbers(value);
            if (numbers.Count >= 2) return new Vector2((float)numbers[0], (float)numbers[1]);
            throw new Exception("Вектор ожидается как [x,y]");
        }

        private static Vector4 ToVector4(object value)
        {
            List<double> numbers = Json.Numbers(value);
            if (numbers.Count >= 4) return new Vector4((float)numbers[0], (float)numbers[1], (float)numbers[2], (float)numbers[3]);
            if (numbers.Count == 3) return new Vector4((float)numbers[0], (float)numbers[1], (float)numbers[2], 0);
            throw new Exception("Вектор ожидается как [x,y,z,w]");
        }

        private static Color ToColor(object value)
        {
            if (value is string text)
            {
                Color parsed;
                if (ColorUtility.TryParseHtmlString(text, out parsed)) return parsed;
                throw new Exception("Не понял цвет: " + text);
            }
            List<double> numbers = Json.Numbers(value);
            if (numbers.Count >= 3)
            {
                return new Color((float)numbers[0], (float)numbers[1], (float)numbers[2], numbers.Count > 3 ? (float)numbers[3] : 1f);
            }
            throw new Exception("Цвет ожидается как [r,g,b(,a)] в 0..1 или '#RRGGBB'");
        }

        private static List<object> Vector3ToList(Vector3 vector)
        {
            return new List<object> { vector.x, vector.y, vector.z };
        }

        internal static void MarkDirty(GameObject go)
        {
            if (go == null) return;
            EditorUtility.SetDirty(go);
            Scene scene = go.scene;
            if (scene.IsValid() && scene.isLoaded) EditorSceneManager.MarkSceneDirty(scene);
        }

        private static SerializedObject BuildSerializedObjectForComponent(Component component)
        {
            return new SerializedObject(component);
        }

        internal static Dictionary<string, object> DescribeBrief(GameObject go)
        {
            var result = new Dictionary<string, object>();
            result["name"] = go.name;
            result["path"] = PathOf(go.transform);
            result["instanceId"] = go.GetInstanceID();
            result["active"] = go.activeSelf;

            Transform transform = go.transform;
            result["transform"] = new Dictionary<string, object>
            {
                { "position", Vector3ToList(transform.position) },
                { "rotation", Vector3ToList(transform.eulerAngles) },
                { "scale", Vector3ToList(transform.localScale) },
                { "parent", transform.parent != null ? PathOf(transform.parent) : null }
            };

            var components = new List<object>();
            foreach (Component component in go.GetComponents<Component>())
            {
                components.Add(component == null ? "<missing>" : component.GetType().Name);
            }
            result["components"] = components;
            return result;
        }

        /// <summary>Полный разбор объекта или краткая сводка, если не передан "full": true.</summary>
        private static object DescribeByMode(GameObject go, Dictionary<string, object> args)
        {
            return Json.Bool(args, "full", false) ? (object)DescribeObject(go) : DescribeBrief(go);
        }

        internal static Dictionary<string, object> DescribeObject(GameObject go)
        {
            var result = new Dictionary<string, object>();
            result["name"] = go.name;
            result["path"] = PathOf(go.transform);
            result["instanceId"] = go.GetInstanceID();
            result["activeSelf"] = go.activeSelf;
            result["activeInHierarchy"] = go.activeInHierarchy;
            result["tag"] = go.tag;
            result["layer"] = LayerMask.LayerToName(go.layer);
            result["scene"] = go.scene.name;

            Transform transform = go.transform;
            result["transform"] = new Dictionary<string, object>
            {
                { "position", Vector3ToList(transform.position) },
                { "rotation", Vector3ToList(transform.eulerAngles) },
                { "scale", Vector3ToList(transform.localScale) },
                { "parent", transform.parent != null ? PathOf(transform.parent) : null }
            };

            var components = new List<object>();
            foreach (Component component in go.GetComponents<Component>())
            {
                if (component == null)
                {
                    components.Add(new Dictionary<string, object> { { "type", "<missing>" } });
                    continue;
                }

                var info = new Dictionary<string, object>();
                info["type"] = component.GetType().Name;
                info["fullType"] = component.GetType().FullName;
                var behaviour = component as Behaviour;
                if (behaviour != null) info["enabled"] = behaviour.enabled;
                info["properties"] = DescribeProperties(component, 60);
                components.Add(info);
            }
            result["components"] = components;
            return result;
        }

        private static List<object> DescribeProperties(Component component, int limit)
        {
            var list = new List<object>();
            SerializedObject serializedObject = BuildSerializedObjectForComponent(component);
            serializedObject.Update();

            SerializedProperty property = serializedObject.GetIterator();
            if (!property.NextVisible(true)) return list;

            do
            {
                if (property.depth > 0) continue;
                if (property.name == "m_Script") continue;

                var item = new Dictionary<string, object>();
                item["name"] = property.name;
                item["label"] = property.displayName;
                item["type"] = property.propertyType.ToString();
                item["editable"] = property.editable;
                try
                {
                    item["value"] = ReadPropertyValue(property);
                }
                catch
                {
                    item["value"] = null;
                }
                list.Add(item);
            }
            while (property.NextVisible(false) && list.Count < limit);

            return list;
        }

        internal static object ReadPropertyValue(SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.ArraySize:
                case SerializedPropertyType.LayerMask:
                    return property.longValue;
                case SerializedPropertyType.Boolean:
                    return property.boolValue;
                case SerializedPropertyType.Float:
                    return property.doubleValue;
                case SerializedPropertyType.String:
                    return property.stringValue;
                case SerializedPropertyType.Color:
                    Color color = property.colorValue;
                    return new List<object> { color.r, color.g, color.b, color.a };
                case SerializedPropertyType.Vector2:
                    Vector2 vector2 = property.vector2Value;
                    return new List<object> { vector2.x, vector2.y };
                case SerializedPropertyType.Vector3:
                    Vector3 vector3 = property.vector3Value;
                    return new List<object> { vector3.x, vector3.y, vector3.z };
                case SerializedPropertyType.Vector4:
                    Vector4 vector4 = property.vector4Value;
                    return new List<object> { vector4.x, vector4.y, vector4.z, vector4.w };
                case SerializedPropertyType.Quaternion:
                    Quaternion quaternion = property.quaternionValue;
                    return new List<object> { quaternion.x, quaternion.y, quaternion.z, quaternion.w };
                case SerializedPropertyType.Rect:
                    Rect rect = property.rectValue;
                    return new List<object> { rect.x, rect.y, rect.width, rect.height };
                case SerializedPropertyType.Enum:
                    if (property.enumValueIndex >= 0 && property.enumValueIndex < property.enumNames.Length)
                    {
                        return property.enumNames[property.enumValueIndex];
                    }
                    return property.intValue;
                case SerializedPropertyType.ObjectReference:
                    return DescribeReference(property.objectReferenceValue);
                case SerializedPropertyType.AnimationCurve:
                    return property.animationCurveValue != null ? "AnimationCurve" : null;
                default:
                    return property.propertyType.ToString();
            }
        }

        private static string DescribeReference(Object referenced)
        {
            if (referenced == null) return null;
            string assetPath = AssetDatabase.GetAssetPath(referenced);
            if (!string.IsNullOrEmpty(assetPath)) return assetPath;
            var gameObject = referenced as GameObject;
            if (gameObject != null) return PathOf(gameObject.transform);
            var component = referenced as Component;
            if (component != null) return PathOf(component.transform) + "::" + component.GetType().Name;
            return referenced.name + " (" + referenced.GetType().Name + ")";
        }

        private static void ApplyPropertyValue(SerializedProperty property, object value)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    property.longValue = (long)Math.Round(Json.ToNumber(value));
                    break;
                case SerializedPropertyType.ArraySize:
                    property.intValue = (int)Math.Round(Json.ToNumber(value));
                    break;
                case SerializedPropertyType.Boolean:
                    property.boolValue = value is bool ? (bool)value : Json.ToNumber(value) != 0;
                    break;
                case SerializedPropertyType.Float:
                    property.doubleValue = Json.ToNumber(value);
                    break;
                case SerializedPropertyType.String:
                    property.stringValue = value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture);
                    break;
                case SerializedPropertyType.Color:
                    property.colorValue = ToColor(value);
                    break;
                case SerializedPropertyType.Vector2:
                    property.vector2Value = ToVector2(value);
                    break;
                case SerializedPropertyType.Vector3:
                    property.vector3Value = ToVector3(value);
                    break;
                case SerializedPropertyType.Vector4:
                    property.vector4Value = ToVector4(value);
                    break;
                case SerializedPropertyType.Quaternion:
                    property.quaternionValue = Quaternion.Euler(ToVector3(value));
                    break;
                case SerializedPropertyType.Rect:
                    {
                        List<double> numbers = Json.Numbers(value);
                        if (numbers.Count < 4) throw new Exception("Rect ожидается как [x,y,width,height]");
                        property.rectValue = new Rect((float)numbers[0], (float)numbers[1], (float)numbers[2], (float)numbers[3]);
                    }
                    break;
                case SerializedPropertyType.LayerMask:
                    if (value is string layerName) property.intValue = LayerMaskFromName(layerName);
                    else property.intValue = (int)Math.Round(Json.ToNumber(value));
                    break;
                case SerializedPropertyType.Enum:
                    if (value is string enumName)
                    {
                        int index = Array.IndexOf(property.enumNames, enumName);
                        if (index < 0) throw new Exception("Нет варианта '" + enumName + "'. Есть: " + string.Join(", ", property.enumNames));
                        property.enumValueIndex = index;
                    }
                    else
                    {
                        property.enumValueIndex = (int)Math.Round(Json.ToNumber(value));
                    }
                    break;
                case SerializedPropertyType.ObjectReference:
                    property.objectReferenceValue = ResolveObjectReference(value);
                    break;
                default:
                    throw new Exception("Тип поля " + property.propertyType + " пока не поддерживается. Используй путь внутрь структуры, например \"m_Size.x\"");
            }
        }

        private static int LayerMaskFromName(string layerName)
        {
            int layer = LayerMask.NameToLayer(layerName);
            if (layer < 0) throw new Exception("Слой не найден: " + layerName);
            return 1 << layer;
        }

        private static Object ResolveObjectReference(object value)
        {
            if (value == null) return null;
            if (value is string text)
            {
                if (text.Length == 0) return null;

                // "Assets/foo.png::Texture" — явно взять текстуру, а не спрайт.
                if (text.EndsWith("::Texture", StringComparison.OrdinalIgnoreCase))
                {
                    return AssetDatabase.LoadAssetAtPath<Texture2D>(text.Substring(0, text.Length - "::Texture".Length));
                }
                // "Assets/foo.png::Sprite" — явно взять спрайт.
                bool wantSprite = text.EndsWith("::Sprite", StringComparison.OrdinalIgnoreCase);
                string assetPath = wantSprite ? text.Substring(0, text.Length - "::Sprite".Length) : text;

                Object sprite = LoadSpriteAtPath(assetPath);
                if (wantSprite) return sprite;

                Object asset = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
                if (asset != null)
                {
                    // PNG, импортированный как Sprite, отдаём спрайтом — это нужно для Image.m_Sprite.
                    if (asset is Texture2D && sprite != null) return sprite;
                    return asset;
                }

                GameObject sceneObject = ResolveGameObjectByPath(assetPath);
                if (sceneObject != null) return sceneObject;
                throw new Exception("Не нашёл ни ассет, ни объект сцены: " + text);
            }
            if (value is long || value is double)
            {
                return EditorUtility.InstanceIDToObject((int)Json.ToNumber(value));
            }
            Dictionary<string, object> dict = Json.AsDict(value);
            if (dict != null)
            {
                string path = Json.Str(dict, "path");
                string componentName = Json.Str(dict, "component");
                GameObject go = ResolveGameObjectByPath(path);
                if (go == null) throw new Exception("Объект не найден: " + path);
                if (string.IsNullOrEmpty(componentName)) return go;
                Component component = GetComponentOn(go, componentName);
                if (component == null) throw new Exception("Компонент не найден: " + componentName + " на " + path);
                return component;
            }
            return null;
        }

        private static Sprite LoadSpriteAtPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            Object[] all;
            try
            {
                all = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            }
            catch
            {
                return null;
            }
            if (all == null) return null;
            foreach (Object item in all)
            {
                var sprite = item as Sprite;
                if (sprite != null) return sprite;
            }
            return null;
        }

        private static string ResolveScenePath(string sceneArg)
        {
            string candidate = sceneArg.Replace('\\', '/');
            if (!candidate.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                string withPrefix = "Assets/" + candidate;
                if (File.Exists(withPrefix)) candidate = withPrefix;
                else if (File.Exists(withPrefix + ".unity")) candidate = withPrefix + ".unity";
            }
            if (File.Exists(candidate) && candidate.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) return candidate;

            string sceneName = System.IO.Path.GetFileNameWithoutExtension(sceneArg);
            string[] guids = AssetDatabase.FindAssets(sceneName + " t:Scene");
            if (guids.Length == 0) throw new Exception("Сцена не найдена: " + sceneArg);
            return AssetDatabase.GUIDToAssetPath(guids[0]);
        }

        private static void EnsureAssetFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return;
            folder = folder.Replace('\\', '/');
            if (!folder.StartsWith("Assets", StringComparison.OrdinalIgnoreCase)) return;
            if (AssetDatabase.IsValidFolder(folder)) return;

            string[] parts = folder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        private static string ScreenshotPath()
        {
            string directory = System.IO.Path.Combine(Directory.GetCurrentDirectory(), "Library", "AgentBridge", "shots");
            if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
            return System.IO.Path.Combine(directory, "shot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
        }

        internal static void Schedule(Action action, double delaySeconds)
        {
            double fireAt = EditorApplication.timeSinceStartup + delaySeconds;
            EditorApplication.CallbackFunction tick = null;
            tick = delegate
            {
                if (EditorApplication.timeSinceStartup < fireAt) return;
                EditorApplication.update -= tick;
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    BridgeLog.Add("отложенное действие упало: " + e.Message, LogType.Error);
                }
            };
            EditorApplication.update += tick;
        }
    }
}
