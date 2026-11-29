using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// WalkPlayer（Assembly-CSharp）が「入力中」とみなして歩くのを止める判定（IsTyping）を確かめる。
    /// 入力中は、EventSystem の選択中の GameObject が画面に出ていて（activeInHierarchy）、その InputField か TMP_InputField に
    /// フォーカスがある（isFocused）ときだけ成り立つ。閉じた（非アクティブの）入力欄が選択中のまま残っていても入力中ではない。
    /// 起動時の初期化（非アクティブのまま入力欄を Select する）と、Esc や右クリックでチャット画面を閉じた後の両方でこの形になる。
    /// asmdef から Assembly-CSharp は参照できないので、型は名前で取り、IsTyping は反射で呼ぶ。
    /// EditMode では EventSystem の OnEnable が動かず EventSystem.current に登録されないので、登録先の一覧に反射で入れ、
    /// 入力欄のフォーカスも LateUpdate が動かないので、isFocused が返す欄に反射で書く。どちらも書いた後に公開 API で読み返して確かめる。
    /// 歩けるかの判断（CanWalk）が IsTyping を使っていることは WalkPlayer.cs のソースで確かめる。
    /// </summary>
    public class WalkPlayerTypingTests
    {
        private const string RelativePath = "VRMate/Runtime/WalkPlayer.cs";

        // テストからの差し替え用。検査の検出力を WalkPlayer.cs を書き換えずに確かめるため、別のソースファイルを指せる
        private const string SourceOverrideVariable = "VRMATE_TEST_WALKPLAYER_SOURCE";

        private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.NonPublic;

        private static readonly Type WalkPlayerType = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");

        private readonly List<GameObject> _created = new List<GameObject>();
        private List<EventSystem> _savedEventSystems;

        [SetUp]
        public void SetUp()
        {
            var registered = RegisteredEventSystems();
            _savedEventSystems = registered.ToList();
            registered.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in _created)
            {
                if (go != null)
                {
                    Object.DestroyImmediate(go);
                }
            }

            _created.Clear();

            var registered = RegisteredEventSystems();
            registered.Clear();
            registered.AddRange(_savedEventSystems.Where(e => e != null));
        }

        // ---- 閉じた入力欄が選択中のままでも、歩くのを止めない ----

        /// <summary>起動直後、閉じたチャット画面（非アクティブの親）の中の入力欄が選択中でも、入力中ではない。</summary>
        [TestCase(typeof(InputField))]
        [TestCase(typeof(TMP_InputField))]
        public void FieldInClosedPanelSelectedAtStartup_IsNotTyping(Type fieldType)
        {
            // Arrange
            UseEventSystem();
            var panel = NewObject("ChatMenuPanel");
            panel.SetActive(false);
            var field = NewField(fieldType, panel);

            // Act
            Select(field);

            // Assert
            Assert.That(field.gameObject.activeInHierarchy, Is.False, "入力欄が画面に出ていない前提が崩れている");
            Assert.That(IsTyping(), Is.False, Describe(field));
        }

        /// <summary>入力欄そのものが非アクティブのまま選択中でも、入力中ではない。</summary>
        [TestCase(typeof(InputField))]
        [TestCase(typeof(TMP_InputField))]
        public void InactiveFieldSelected_IsNotTyping(Type fieldType)
        {
            // Arrange
            UseEventSystem();
            var panel = NewObject("ChatMenuPanel");
            var field = NewField(fieldType, panel);
            field.gameObject.SetActive(false);

            // Act
            Select(field);

            // Assert
            Assert.That(field.gameObject.activeInHierarchy, Is.False, "入力欄が画面に出ていない前提が崩れている");
            Assert.That(IsTyping(), Is.False, Describe(field));
        }

        /// <summary>入力中にチャット画面を Esc や右クリックで閉じ（親を非アクティブにし）、入力欄が選択中のまま残っても、入力中ではない。</summary>
        [TestCase(typeof(InputField))]
        [TestCase(typeof(TMP_InputField))]
        public void PanelClosedWhileTyping_IsNotTyping(Type fieldType)
        {
            // Arrange
            UseEventSystem();
            var panel = NewObject("ChatMenuPanel");
            var field = NewField(fieldType, panel);
            Select(field);
            SetFocused(field, true);

            // Act
            panel.SetActive(false);

            // Assert
            Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(field.gameObject), "閉じた後も入力欄が選択中のまま残る前提が崩れている");
            Assert.That(IsTyping(), Is.False, Describe(field));
        }

        /// <summary>非アクティブの入力欄にフォーカスの印が残っていても、画面に出ていなければ入力中ではない。</summary>
        [TestCase(typeof(InputField))]
        [TestCase(typeof(TMP_InputField))]
        public void InactiveFieldStillMarkedFocused_IsNotTyping(Type fieldType)
        {
            // Arrange
            // 本来は非アクティブになるとフォーカスは外れるが、判定は画面に出ていることも条件にする
            UseEventSystem();
            var panel = NewObject("ChatMenuPanel");
            var field = NewField(fieldType, panel);
            panel.SetActive(false);
            Select(field);

            // Act
            SetFocused(field, true);

            // Assert
            Assert.That(IsTyping(), Is.False, Describe(field));
        }

        /// <summary>画面に出ている入力欄が選択中でも、フォーカスが無ければ入力中ではない。</summary>
        [TestCase(typeof(InputField))]
        [TestCase(typeof(TMP_InputField))]
        public void ShownFieldWithoutFocus_IsNotTyping(Type fieldType)
        {
            // Arrange
            UseEventSystem();
            var panel = NewObject("ChatMenuPanel");
            var field = NewField(fieldType, panel);

            // Act
            Select(field);
            SetFocused(field, false);

            // Assert
            Assert.That(field.gameObject.activeInHierarchy, Is.True, "入力欄が画面に出ている前提が崩れている");
            Assert.That(IsTyping(), Is.False, Describe(field));
        }

        // ---- 画面に出ていてフォーカスのある入力欄があるときは歩かない ----

        /// <summary>画面に出ていてフォーカスのある入力欄が選択中なら、入力中である。</summary>
        [TestCase(typeof(InputField))]
        [TestCase(typeof(TMP_InputField))]
        public void ShownFocusedField_IsTyping(Type fieldType)
        {
            // Arrange
            UseEventSystem();
            var panel = NewObject("ChatMenuPanel");
            var field = NewField(fieldType, panel);

            // Act
            Select(field);
            SetFocused(field, true);

            // Assert
            Assert.That(field.gameObject.activeInHierarchy, Is.True, "入力欄が画面に出ている前提が崩れている");
            Assert.That(IsTyping(), Is.True, Describe(field));
        }

        /// <summary>閉じたチャット画面を開き直し、入力欄にフォーカスが戻れば、また入力中になる。</summary>
        [TestCase(typeof(InputField))]
        [TestCase(typeof(TMP_InputField))]
        public void PanelReopenedAndFocused_IsTypingAgain(Type fieldType)
        {
            // Arrange
            UseEventSystem();
            var panel = NewObject("ChatMenuPanel");
            panel.SetActive(false);
            var field = NewField(fieldType, panel);
            Select(field);

            // Act
            panel.SetActive(true);
            SetFocused(field, true);

            // Assert
            Assert.That(IsTyping(), Is.True, Describe(field));
        }

        /// <summary>EventSystem が無ければ、入力中ではない。</summary>
        [Test]
        public void NoEventSystem_IsNotTyping()
        {
            // Arrange
            var panel = NewObject("ChatMenuPanel");
            var field = NewField(typeof(InputField), panel);
            SetFocused(field, true);
            Assert.That(EventSystem.current, Is.Null, "EventSystem が無い前提が崩れている");

            // Act
            var typing = IsTyping();

            // Assert
            Assert.That(typing, Is.False);
        }

        /// <summary>何も選択されていなければ、画面にフォーカスのある入力欄があっても入力中ではない（選択中のものだけを見る）。</summary>
        [Test]
        public void NothingSelected_IsNotTyping()
        {
            // Arrange
            UseEventSystem();
            var panel = NewObject("ChatMenuPanel");
            var field = NewField(typeof(InputField), panel);
            SetFocused(field, true);

            // Act
            Select((GameObject)null);

            // Assert
            Assert.That(IsTyping(), Is.False, Describe(field));
        }

        /// <summary>選択中のものが入力欄でなければ（ボタンなど）、画面に出ていても入力中ではない。</summary>
        [Test]
        public void SelectedNonInputField_IsNotTyping()
        {
            // Arrange
            UseEventSystem();
            var button = NewObject("Button").AddComponent<Button>();

            // Act
            Select(button.gameObject);

            // Assert
            Assert.That(button.gameObject.activeInHierarchy, Is.True, "ボタンが画面に出ている前提が崩れている");
            Assert.That(IsTyping(), Is.False);
        }

        /// <summary>歩けるかの判断（CanWalk）は、入力中の判定（IsTyping）を使う。</summary>
        [Test]
        public void CanWalk_ConsultsIsTyping()
        {
            // Arrange
            var code = ReadSource();

            // Act
            var body = MethodBody(code, "CanWalk");

            // Assert
            Assert.That(Regex.IsMatch(body, @"(?<![\w.])IsTyping\s*\(\s*\)"), Is.True, "CanWalk が IsTyping() を呼んでいない: " + body.Trim());
        }

        // ---- ハーネス ----

        /// <summary>WalkPlayer の private static bool IsTyping() を呼ぶ。</summary>
        private static bool IsTyping()
        {
            Assert.That(WalkPlayerType, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い");
            var method = WalkPlayerType.GetMethod("IsTyping", StaticMembers, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "WalkPlayer に引数なしの static IsTyping() が無い");
            Assert.That(method.ReturnType, Is.EqualTo(typeof(bool)), "WalkPlayer.IsTyping() の戻り値が bool ではない");
            return (bool)method.Invoke(null, null);
        }

        /// <summary>EventSystem.current が返す一覧（EventSystem の private static m_EventSystems）。</summary>
        private static List<EventSystem> RegisteredEventSystems()
        {
            var field = typeof(EventSystem).GetField("m_EventSystems", StaticMembers);
            Assert.That(field, Is.Not.Null, "EventSystem に m_EventSystems が無い（EventSystem.current を差し替えられない）");
            var list = field.GetValue(null) as List<EventSystem>;
            Assert.That(list, Is.Not.Null, "EventSystem.m_EventSystems が List<EventSystem> ではない");
            return list;
        }

        /// <summary>EventSystem を作り、EventSystem.current がそれを返す状態にする。</summary>
        private EventSystem UseEventSystem()
        {
            var events = NewObject("EventSystem").AddComponent<EventSystem>();
            var registered = RegisteredEventSystems();
            if (!registered.Contains(events))
            {
                registered.Insert(0, events);
            }

            Assert.That(EventSystem.current, Is.SameAs(events), "EventSystem.current を差し替えられない");
            return events;
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        /// <summary>parent の子に fieldType（InputField か TMP_InputField）の入力欄を作る。</summary>
        private static Selectable NewField(Type fieldType, GameObject parent)
        {
            var go = new GameObject(fieldType.Name);
            go.transform.SetParent(parent.transform, false);
            var field = go.AddComponent(fieldType) as Selectable;
            Assert.That(field, Is.Not.Null, fieldType.Name + " を付けられない");
            return field;
        }

        private static void Select(Selectable field)
        {
            Select(field.gameObject);
        }

        private static void Select(GameObject go)
        {
            var events = EventSystem.current;
            Assert.That(events, Is.Not.Null, "EventSystem.current が無い");
            events.SetSelectedGameObject(go);
            Assert.That(events.currentSelectedGameObject, Is.SameAs(go), "選択を差し替えられない");
        }

        /// <summary>入力欄の isFocused が focused を返す状態にする（isFocused が返す private な m_AllowInput に書く）。</summary>
        private static void SetFocused(Selectable field, bool focused)
        {
            var flag = field.GetType().GetField("m_AllowInput", InstanceMembers);
            Assert.That(flag, Is.Not.Null, field.GetType().Name + " に m_AllowInput が無い（フォーカスを作れない）");
            flag.SetValue(field, focused);
            Assert.That(IsFocused(field), Is.EqualTo(focused), field.GetType().Name + " の isFocused を " + focused + " にできない");
        }

        private static bool IsFocused(Selectable field)
        {
            if (field is InputField legacy)
            {
                return legacy.isFocused;
            }

            if (field is TMP_InputField tmp)
            {
                return tmp.isFocused;
            }

            Assert.Fail("入力欄ではない: " + field.GetType().Name);
            return false;
        }

        private static string Describe(Selectable field)
        {
            return "（" + field.GetType().Name + "・activeInHierarchy " + field.gameObject.activeInHierarchy + "・isFocused " + IsFocused(field) + "）";
        }

        /// <summary>WalkPlayer.cs を読み、コメントと文字列・文字リテラルの中身を除いたものを返す。</summary>
        private static string ReadSource()
        {
            var overridePath = Environment.GetEnvironmentVariable(SourceOverrideVariable);
            var path = string.IsNullOrEmpty(overridePath) ? Path.Combine(Application.dataPath, RelativePath) : overridePath;
            Assert.That(File.Exists(path), Is.True, "WalkPlayer.cs が見つからない: " + path);

            var source = File.ReadAllText(path);
            Assert.That(source, Is.Not.Empty, "WalkPlayer.cs が空: " + path);

            var code = Regex.Replace(
                source,
                @"//[^\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])*'",
                m => m.Value.StartsWith("/", StringComparison.Ordinal) ? new string(' ', m.Length) : "\"\"",
                RegexOptions.Singleline);
            Assert.That(Regex.IsMatch(code, @"(?<![\w.])class\s+WalkPlayer\b"), Is.True, "WalkPlayer.cs に WalkPlayer クラスが無い: " + path);
            return code;
        }

        /// <summary>bool name() の本文（ブロックなら { } の内側、式本体なら式）。宣言がちょうど 1 つでなければテストを失敗させる。</summary>
        private static string MethodBody(string code, string name)
        {
            var matches = Regex.Matches(code, @"(?<![\w.])bool\s+" + name + @"\s*\(\s*\)\s*(\{|=>)");
            Assert.That(matches.Count, Is.EqualTo(1), "bool " + name + "() の宣言がちょうど 1 つ見つからない");

            var marker = matches[0].Groups[1];
            if (marker.Value == "=>")
            {
                var end = code.IndexOf(';', marker.Index);
                Assert.That(end, Is.GreaterThan(marker.Index), name + " の式本体の終わりが見つからない");
                return code.Substring(marker.Index + 2, end - marker.Index - 2);
            }

            var depth = 0;
            for (var i = marker.Index; i < code.Length; i++)
            {
                depth += code[i] == '{' ? 1 : code[i] == '}' ? -1 : 0;
                if (depth == 0)
                {
                    return code.Substring(marker.Index + 1, i - marker.Index - 1);
                }
            }

            Assert.Fail(name + " の本文の閉じ括弧が見つからない");
            return string.Empty;
        }
    }
}
