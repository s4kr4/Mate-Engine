using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// サンプルの ChatBot（Assembly-CSharp）の入れ子にある IChatPanel の実装が、ChatBot を子孫に持つ MenuActions の menu を閉じることを確かめる。
    /// Close は、MenuActions の menuEntries にある menu のうち ChatBot を子孫に持つもの（チャット画面）を SetActive(false) にし、ほかの GameObject は変えない。
    /// そういう menu が見つからないときは何もしない。
    /// asmdef から Assembly-CSharp は参照できないので、型は名前で取り、入れ子のクラスは ChatBot を渡して反射で作る。
    /// 場面はシーンと同じ形の階層（menu の子孫に ChatBot）を作る。EditMode では Unity のメッセージ（Awake・OnEnable など）は呼ばれない。
    /// </summary>
    public class ChatBotMenuPanelTests
    {
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void DestroyCreatedObjects()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
        }

        /// <summary>作った場面。Menu は menuEntries にある menu、Chat は ChatBot を持つ GameObject。</summary>
        private sealed class Scene
        {
            public GameObject Menu;
            public GameObject Chat;
            public GameObject OtherMenu;
            public IChatPanel Panel;
        }

        // ---- 見つかるとき ----

        /// <summary>ChatBot を子孫に持つ menu が開いているとき、Close はその menu を SetActive(false) にし、IsOpen は false になる。ChatBot の GameObject そのものとほかの GameObject は変えない。</summary>
        [Test]
        public void Close_DeactivatesTheMenuHoldingChatBot()
        {
            var scene = Arrange(chatInMenu: true);
            Assert.That(scene.Panel.IsOpen, Is.True, "ハーネス: Close の前に IsOpen が true ではない");
            var before = ActiveStates();

            InvokeClose(scene.Panel);

            Assert.That(scene.Menu.activeSelf, Is.False, "ChatBot を子孫に持つ menu が閉じていない");
            Assert.That(scene.Panel.IsOpen, Is.False, "Close の後に IsOpen が false ではない");
            Assert.That(scene.Chat.activeSelf, Is.True, "ChatBot の GameObject そのものを SetActive(false) にした");
            Assert.That(ChangedObjects(before), Is.EqualTo(new[] { scene.Menu.name }), "menu のほかの GameObject の activeSelf が変わった");
        }

        /// <summary>ChatBot を子孫に持つ menu がすでに閉じているとき、Close しても閉じたままで、ほかの GameObject は変えない。</summary>
        [Test]
        public void Close_KeepsTheMenuClosed_WhenAlreadyClosed()
        {
            var scene = Arrange(chatInMenu: true);
            scene.Menu.SetActive(false);
            Assert.That(scene.Panel.IsOpen, Is.False, "ハーネス: 閉じた menu で IsOpen が false ではない");
            var before = ActiveStates();

            InvokeClose(scene.Panel);

            Assert.That(scene.Menu.activeSelf, Is.False, "閉じていた menu が開いた");
            Assert.That(ChangedObjects(before), Is.Empty, "GameObject の activeSelf が変わった");
        }

        // ---- 見つからないとき ----

        /// <summary>ChatBot を子孫に持つ menu が menuEntries に無いとき、Close は何もしない（例外を出さず、どの GameObject の activeSelf も変えない）。</summary>
        [Test]
        public void Close_DoesNothing_WhenNoMenuHoldsChatBot()
        {
            var scene = Arrange(chatInMenu: false);
            var close = CloseMethod();
            var before = ActiveStates();

            Assert.DoesNotThrow(() => close.Invoke(scene.Panel, null));

            Assert.That(ChangedObjects(before), Is.Empty, "見つからないのに GameObject の activeSelf が変わった");
            Assert.That(scene.OtherMenu.activeSelf, Is.True, "ChatBot を子孫に持たない menu を閉じた");
            Assert.That(scene.Chat.activeSelf, Is.True, "ChatBot の GameObject を閉じた");
        }

        // ---- ハーネス ----

        /// <summary>
        /// MenuActions と、その menuEntries にある menu（OtherMenu は ChatBot を子孫に持たない menu）を作る。
        /// chatInMenu なら ChatBot を menu の子に、そうでなければ menuEntries に無い親の子に置く。Panel は ChatBot を渡して作った IChatPanel の実装。
        /// </summary>
        private Scene Arrange(bool chatInMenu)
        {
            var scene = new Scene();
            scene.Menu = NewObject("ChatMenuPanel (test)");
            scene.OtherMenu = NewObject("OtherMenu (test)");
            var outside = NewObject("Outside Menus (test)");

            scene.Chat = new GameObject("Chat (test)");
            scene.Chat.transform.SetParent(chatInMenu ? scene.Menu.transform : outside.transform, false);
            var chatBot = scene.Chat.AddComponent(GameType("LLMUnitySamples.ChatBot"));

            var entryType = GameType("MenuEntry");
            var actionsType = GameType("MenuActions");
            var actions = NewObject("MenuActions (test)").AddComponent(actionsType);
            var entries = actionsType.GetField("menuEntries").GetValue(actions) as IList;
            Assert.That(entries, Is.Not.Null, "ハーネス: MenuActions.menuEntries を読めない");
            foreach (var menu in chatInMenu ? new[] { scene.OtherMenu, scene.Menu } : new[] { scene.OtherMenu })
            {
                var entry = Activator.CreateInstance(entryType);
                entryType.GetField("menu").SetValue(entry, menu);
                entries.Add(entry);
            }

            scene.Panel = NewChatPanel(chatBot);
            Assert.That(scene.Chat.transform.IsChildOf(scene.Menu.transform), Is.EqualTo(chatInMenu), "ハーネス: ChatBot の置き場所が意図と違う");
            return scene;
        }

        /// <summary>ChatBot の入れ子にある IChatPanel の実装を、chatBot を渡して作る。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static IChatPanel NewChatPanel(Component chatBot)
        {
            var chatBotType = chatBot.GetType();
            var types = chatBotType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                .Where(type => typeof(IChatPanel).IsAssignableFrom(type) && !type.IsAbstract)
                .ToList();
            Assert.That(types.Count, Is.EqualTo(1), "ChatBot の入れ子に IChatPanel を実装するクラスがちょうど 1 つ無い（" + types.Count + " 個）");

            var constructor = types[0].GetConstructor(InstanceMembers, null, new[] { chatBotType }, null);
            Assert.That(constructor, Is.Not.Null, types[0].Name + " に ChatBot を 1 つ受け取るコンストラクタが無い");
            return (IChatPanel)constructor.Invoke(new object[] { chatBot });
        }

        /// <summary>IChatPanel の引数なしの Close()（明示的な実装でも呼べるよう、実装クラスではなくインターフェースのメソッドを通す）。</summary>
        private static MethodInfo CloseMethod()
        {
            var close = typeof(IChatPanel).GetMethod("Close", Type.EmptyTypes);
            Assert.That(close, Is.Not.Null, "IChatPanel に引数なしの Close() が無い");
            return close;
        }

        /// <summary>panel の IChatPanel.Close() を呼ぶ。Close の中で出た例外は、そのまま出す。</summary>
        private static void InvokeClose(IChatPanel panel)
        {
            var close = CloseMethod();
            try
            {
                close.Invoke(panel, null);
            }
            catch (TargetInvocationException e)
            {
                throw e.InnerException ?? e;
            }
        }

        /// <summary>読み込まれているシーンの全 GameObject（非アクティブを含む）の activeSelf。キーは GameObject。</summary>
        private Dictionary<GameObject, bool> ActiveStates()
        {
            var states = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Select(transform => transform.gameObject)
                .Distinct()
                .ToDictionary(go => go, go => go.activeSelf);
            Assert.That(_created.All(states.ContainsKey), Is.True, "ハーネス: 作った GameObject が activeSelf の一覧に無い");
            return states;
        }

        /// <summary>before から activeSelf が変わった GameObject の名前（壊れたもの・新しくできたものを含む）。</summary>
        private List<string> ChangedObjects(Dictionary<GameObject, bool> before)
        {
            var after = ActiveStates();
            var changed = before.Where(pair => pair.Key == null || !after.ContainsKey(pair.Key) || after[pair.Key] != pair.Value).Select(pair => pair.Key == null ? "（壊れた GameObject）" : pair.Key.name);
            var added = after.Keys.Where(go => !before.ContainsKey(go)).Select(go => go.name + "（新しくできた）");
            return changed.Concat(added).OrderBy(name => name, StringComparer.Ordinal).ToList();
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        /// <summary>Assembly-CSharp（VRMate.WalkPlayer がある assembly）。</summary>
        private static Assembly GameAssembly()
        {
            var anchor = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");
            Assert.That(anchor, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い（Assembly-CSharp を読めない）");
            return anchor.Assembly;
        }

        private static Type GameType(string fullName)
        {
            var type = GameAssembly().GetType(fullName);
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に " + fullName + " が無い");
            return type;
        }
    }
}
