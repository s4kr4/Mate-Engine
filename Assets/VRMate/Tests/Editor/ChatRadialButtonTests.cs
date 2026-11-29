using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// タスクバーに座っている間もラジアルメニューにチャットのボタンを出す部品（ChatRadialButton、Assembly-CSharp）を確かめる。
    /// ChatRadialButton.ShowWhileTaskbarSitting() は、シーン内の Xamin.Button（非アクティブを含む）のうち id が "chat" と完全に一致するものの
    /// hideIfAnimatorBool から "isTaskbarSit" と完全に一致する名前をすべて除き、ほかの名前は元の順のまま残す。見つかった chat ボタンの数を返す。
    /// chat 以外のボタンと、chat ボタンの hideIfStateName・showOnlyIfAnimatorBool・showOnlyIfStateName は変えない。
    /// chat ボタンが 1 つも無いときは、"[VRMate] " で始まる警告を 1 回出して 0 を返す。VRMateBootstrap は起動時（CreateComponents）にこれを呼ぶ。
    /// asmdef から Assembly-CSharp は参照できないので、Xamin.Button と ChatRadialButton は名前で取り、フィールドとメソッドは反射で使う。
    /// VRMateBootstrap が呼んでいることは、ソースファイルを読んで、コメントと文字列リテラルの中身を除いて調べる。
    /// </summary>
    public class ChatRadialButtonTests
    {
        private const string ChatId = "chat";
        private const string TaskbarSit = "isTaskbarSit";

        private const string BootstrapRelativePath = "VRMate/Runtime/VRMateBootstrap.cs";

        // テストからの差し替え用。ChatBotReplyTextTests・ChatPanelPlacementTests と同じ変数で、VRMateBootstrap.cs を書き換えずに別のソースファイルを指せる
        private const string BootstrapOverrideVariable = "VRMATE_TEST_BOOTSTRAP_SOURCE";

        private static readonly string[] ArrayFields = { "hideIfAnimatorBool", "hideIfStateName", "showOnlyIfAnimatorBool", "showOnlyIfStateName" };

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<SavedButton> _saved = new List<SavedButton>();

        [SetUp]
        public void SetAsideSceneButtons()
        {
            // EditMode で開いているシーンに本家のボタン（id "chat" を含む）があると、返す数が変わり、呼ぶたびにシーンのデータも書き換わる。
            // テストの間はもとからあるボタンの id を空にして対象から外し、TearDown で id と配列を元に戻す
            foreach (var button in SceneButtons())
            {
                _saved.Add(new SavedButton(button));
                Field("id").SetValue(button, string.Empty);
            }

            var remaining = SceneButtons().Where(button => (string)Field("id").GetValue(button) == ChatId).ToList();
            Assert.That(remaining, Is.Empty, "ハーネス: もとからある chat ボタンを対象から外せていない");
        }

        [TearDown]
        public void RestoreSceneButtons()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            foreach (var saved in _saved)
            {
                saved.Restore();
            }

            _created.Clear();
            _saved.Clear();
        }

        // ---- chat ボタンから isTaskbarSit を除く ----

        /// <summary>
        /// id が chat のボタンの hideIfAnimatorBool から isTaskbarSit が除かれ、他の名前は元の順のまま残る
        /// （[isBigScreenSaver, isBigScreenAlarm, isCustomDancing, isTaskbarSit] は先頭の 3 つになる）。
        /// </summary>
        [Test]
        public void ChatButton_LosesTaskbarSitAndKeepsOtherNamesInOrder()
        {
            // Arrange
            var chat = NewButton("Chat", ChatId, new[] { "isBigScreenSaver", "isBigScreenAlarm", "isCustomDancing", TaskbarSit });

            // Act
            var found = ShowWhileTaskbarSitting();

            // Assert
            Assert.That(Hide(chat), Is.EqualTo(new[] { "isBigScreenSaver", "isBigScreenAlarm", "isCustomDancing" }));
            Assert.That(found, Is.EqualTo(1), "見つかった chat ボタンの数");
        }

        /// <summary>id が chat でないボタン（settings、[isBigScreen, isTaskbarSit]）の hideIfAnimatorBool は変わらない。</summary>
        [Test]
        public void OtherButton_KeepsHideIfAnimatorBool()
        {
            // Arrange
            var settings = NewButton("Settings", "settings", new[] { "isBigScreen", TaskbarSit });
            var chat = NewButton("Chat", ChatId, new[] { "isBigScreen", TaskbarSit });

            // Act
            ShowWhileTaskbarSitting();

            // Assert
            Assert.That(Hide(settings), Is.EqualTo(new[] { "isBigScreen", TaskbarSit }), "settings ボタン");
            Assert.That(Hide(chat), Is.EqualTo(new[] { "isBigScreen" }), "ハーネス: 同じ場面の chat ボタンからは除かれる");
        }

        /// <summary>
        /// 非アクティブな GameObject にある chat ボタンと、非アクティブな親の下にある chat ボタンからも isTaskbarSit が除かれ、
        /// どちらも見つかった数に入る。
        /// </summary>
        [Test]
        public void InactiveChatButtons_LoseTaskbarSit()
        {
            // Arrange
            var inactive = NewButton("Chat (inactive)", ChatId, new[] { "isBigScreenSaver", TaskbarSit });
            inactive.gameObject.SetActive(false);
            var parent = NewObject("Menu (inactive)");
            parent.SetActive(false);
            var underInactiveParent = NewButton("Chat (under inactive parent)", ChatId, new[] { TaskbarSit, "isCustomDancing" }, parent);
            Assert.That(inactive.gameObject.activeInHierarchy || underInactiveParent.gameObject.activeInHierarchy, Is.False, "ハーネス: chat ボタンが非アクティブになっていない");
            Assert.That(underInactiveParent.gameObject.activeSelf, Is.True, "ハーネス: 親だけが非アクティブになっていない");

            // Act
            var found = ShowWhileTaskbarSitting();

            // Assert
            Assert.That(Hide(inactive), Is.EqualTo(new[] { "isBigScreenSaver" }), "非アクティブな GameObject の chat ボタン");
            Assert.That(Hide(underInactiveParent), Is.EqualTo(new[] { "isCustomDancing" }), "非アクティブな親の下の chat ボタン");
            Assert.That(found, Is.EqualTo(2), "見つかった chat ボタンの数");
        }

        /// <summary>chat ボタンが 3 つあれば、すべてから isTaskbarSit が除かれ、3 を返す。</summary>
        [Test]
        public void SeveralChatButtons_AllLoseTaskbarSitAndCountIsReturned()
        {
            // Arrange
            var first = NewButton("Chat 1", ChatId, new[] { "isBigScreenSaver", TaskbarSit });
            var second = NewButton("Chat 2", ChatId, new[] { TaskbarSit });
            var third = NewButton("Chat 3", ChatId, new[] { TaskbarSit, "isBigScreenAlarm" });

            // Act
            var found = ShowWhileTaskbarSitting();

            // Assert
            Assert.That(Hide(first), Is.EqualTo(new[] { "isBigScreenSaver" }), "1 つ目");
            Assert.That(Hide(second), Is.Empty, "2 つ目");
            Assert.That(Hide(third), Is.EqualTo(new[] { "isBigScreenAlarm" }), "3 つ目");
            Assert.That(found, Is.EqualTo(3), "見つかった chat ボタンの数");
        }

        /// <summary>
        /// hideIfAnimatorBool が null・空・isTaskbarSit を含まない chat ボタンでは、例外を出さず、isTaskbarSit を含まないままで、
        /// 空と isTaskbarSit を含まない配列は内容が変わらない。どれも見つかった数に入る。
        /// </summary>
        [Test]
        public void ChatButtonsWithoutTaskbarSit_AreLeftAsTheyAre()
        {
            // Arrange
            var nullNames = NewButton("Chat (null)", ChatId, null);
            var empty = NewButton("Chat (empty)", ChatId, new string[0]);
            var without = NewButton("Chat (without)", ChatId, new[] { "isBigScreenSaver", "isCustomDancing" });
            Assert.That(Hide(nullNames), Is.Null, "ハーネス: hideIfAnimatorBool が null になっていない");
            var show = ShowMethod();

            // Act
            var found = -1;
            Assert.DoesNotThrow(() => found = Invoke(show));

            // Assert
            Assert.That(Hide(nullNames) ?? new string[0], Has.No.Member(TaskbarSit), "null だった chat ボタン");
            Assert.That(Hide(empty), Is.Not.Null.And.Empty, "空だった chat ボタン");
            Assert.That(Hide(without), Is.EqualTo(new[] { "isBigScreenSaver", "isCustomDancing" }), "isTaskbarSit を含まない chat ボタン");
            Assert.That(found, Is.EqualTo(3), "見つかった chat ボタンの数");
        }

        /// <summary>hideIfAnimatorBool に isTaskbarSit が先頭・途中・末尾に 3 回入っていれば、すべて除かれ、他の名前は元の順のまま残る。</summary>
        [Test]
        public void RepeatedTaskbarSit_IsRemovedEverywhere()
        {
            // Arrange
            var chat = NewButton("Chat", ChatId, new[] { TaskbarSit, "isBigScreenSaver", TaskbarSit, "isCustomDancing", TaskbarSit });

            // Act
            ShowWhileTaskbarSitting();

            // Assert
            Assert.That(Hide(chat), Is.EqualTo(new[] { "isBigScreenSaver", "isCustomDancing" }));
        }

        /// <summary>
        /// 名前は大文字小文字を区別して完全一致で比べる。IsTaskbarSit・istaskbarsit・前後に空白の付いた isTaskbarSit は除かれず、
        /// 同じ配列の isTaskbarSit だけが除かれる。
        /// </summary>
        [Test]
        public void OnlyExactTaskbarSitName_IsRemoved()
        {
            // Arrange
            var chat = NewButton("Chat", ChatId, new[] { "IsTaskbarSit", "istaskbarsit", "isTaskbarSit ", " isTaskbarSit", TaskbarSit, "isTaskbarSitting" });

            // Act
            ShowWhileTaskbarSitting();

            // Assert
            Assert.That(Hide(chat), Is.EqualTo(new[] { "IsTaskbarSit", "istaskbarsit", "isTaskbarSit ", " isTaskbarSit", "isTaskbarSitting" }));
        }

        /// <summary>id は大文字小文字を区別して完全一致で比べる。id が Chat・CHAT・chat2・前後に空白の付いた chat のボタンは対象にならず、hideIfAnimatorBool は変わらない。</summary>
        [Test]
        public void OnlyExactChatId_IsTargeted()
        {
            // Arrange
            var others = new[] { "Chat", "CHAT", "chat2", "chat ", " chat" }
                .Select(id => NewButton("Button '" + id + "'", id, new[] { "isBigScreenSaver", TaskbarSit }))
                .ToList();
            var chat = NewButton("Chat", ChatId, new[] { "isBigScreenSaver", TaskbarSit });

            // Act
            var found = ShowWhileTaskbarSitting();

            // Assert
            var changed = others.Where(button => !Hide(button).SequenceEqual(new[] { "isBigScreenSaver", TaskbarSit }))
                .Select(button => "id '" + Field("id").GetValue(button) + "': [" + string.Join(", ", Hide(button)) + "]")
                .ToList();
            Assert.That(changed, Is.Empty, "id が chat と完全に一致しないボタンの hideIfAnimatorBool が変わった");
            Assert.That(Hide(chat), Is.EqualTo(new[] { "isBigScreenSaver" }), "ハーネス: id が chat のボタンからは除かれる");
            Assert.That(found, Is.EqualTo(1), "見つかった chat ボタンの数");
        }

        /// <summary>chat ボタンの hideIfStateName・showOnlyIfAnimatorBool・showOnlyIfStateName は、isTaskbarSit を含んでいても変わらない。</summary>
        [Test]
        public void ChatButton_KeepsOtherConditions()
        {
            // Arrange
            var chat = NewButton("Chat", ChatId, new[] { "isBigScreenSaver", TaskbarSit });
            Set(chat, "hideIfStateName", new[] { "Sit", TaskbarSit });
            Set(chat, "showOnlyIfAnimatorBool", new[] { TaskbarSit });
            Set(chat, "showOnlyIfStateName", new[] { TaskbarSit, "WindowsSit" });

            // Act
            ShowWhileTaskbarSitting();

            // Assert
            Assert.That(Get(chat, "hideIfStateName"), Is.EqualTo(new[] { "Sit", TaskbarSit }), "hideIfStateName");
            Assert.That(Get(chat, "showOnlyIfAnimatorBool"), Is.EqualTo(new[] { TaskbarSit }), "showOnlyIfAnimatorBool");
            Assert.That(Get(chat, "showOnlyIfStateName"), Is.EqualTo(new[] { TaskbarSit, "WindowsSit" }), "showOnlyIfStateName");
            Assert.That(Hide(chat), Is.EqualTo(new[] { "isBigScreenSaver" }), "ハーネス: hideIfAnimatorBool からは除かれる");
        }

        // ---- chat ボタンが無いとき ----

        /// <summary>chat ボタンが 1 つも無いとき（ほかのボタンはある）、例外を出さず 0 を返し、"[VRMate] " で始まる警告を 1 回出す。</summary>
        [Test]
        public void NoChatButton_WarnsOnceAndReturnsZero()
        {
            // Arrange
            var settings = NewButton("Settings", "settings", new[] { "isBigScreen", TaskbarSit });
            var warnings = new List<string>();
            Application.LogCallback collect = (message, stackTrace, type) =>
            {
                if (type == LogType.Warning && message.StartsWith("[VRMate] ", StringComparison.Ordinal))
                {
                    warnings.Add(message);
                }
            };
            var show = ShowMethod();
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[VRMate\] "));

            // Act
            var found = -1;
            Application.logMessageReceived += collect;
            try
            {
                Assert.DoesNotThrow(() => found = Invoke(show));
            }
            finally
            {
                Application.logMessageReceived -= collect;
            }

            // Assert
            Assert.That(found, Is.EqualTo(0), "見つかった chat ボタンの数");
            Assert.That(warnings.Count, Is.EqualTo(1), "[VRMate] で始まる警告の数:\n  " + string.Join("\n  ", warnings));
            Assert.That(Hide(settings), Is.EqualTo(new[] { "isBigScreen", TaskbarSit }), "settings ボタン");
        }

        // ---- 冪等 ----

        /// <summary>2 回呼んでも結果は同じ（2 回目も同じ数を返し、どのボタンの配列も 1 回目の後と同じ）。</summary>
        [Test]
        public void CallingTwice_GivesTheSameResult()
        {
            // Arrange
            var chat = NewButton("Chat", ChatId, new[] { "isBigScreenSaver", "isBigScreenAlarm", "isCustomDancing", TaskbarSit });
            var inactive = NewButton("Chat (inactive)", ChatId, new[] { TaskbarSit, "isCustomDancing", TaskbarSit });
            inactive.gameObject.SetActive(false);
            var settings = NewButton("Settings", "settings", new[] { "isBigScreen", TaskbarSit });

            // Act
            var first = ShowWhileTaskbarSitting();
            var afterFirst = new[] { chat, inactive, settings }.Select(Snapshot).ToList();
            var second = ShowWhileTaskbarSitting();
            var afterSecond = new[] { chat, inactive, settings }.Select(Snapshot).ToList();

            // Assert
            Assert.That(first, Is.EqualTo(2), "1 回目に見つかった chat ボタンの数");
            Assert.That(second, Is.EqualTo(first), "2 回目に見つかった chat ボタンの数");
            Assert.That(afterSecond, Is.EqualTo(afterFirst), "2 回目の後の配列");
            Assert.That(Hide(chat), Is.EqualTo(new[] { "isBigScreenSaver", "isBigScreenAlarm", "isCustomDancing" }), "chat ボタン");
            Assert.That(Hide(inactive), Is.EqualTo(new[] { "isCustomDancing" }), "非アクティブな chat ボタン");
        }

        // ---- 起動時に呼ぶ（VRMateBootstrap） ----

        /// <summary>起動時の VRMateBootstrap は、CreateComponents で ChatRadialButton.ShowWhileTaskbarSitting() を 1 回だけ呼ぶ。</summary>
        [Test]
        public void Bootstrap_CallsShowWhileTaskbarSittingOnceInCreateComponents()
        {
            var bootstrap = ClassBody(ReadCode(BootstrapOverrideVariable, BootstrapRelativePath, "VRMateBootstrap"), "VRMateBootstrap");
            var call = new Regex(@"(?<![\w@.])(?:global::)?(?:VRMate\.)?ChatRadialButton\.ShowWhileTaskbarSitting\(");

            var inCreate = call.Matches(Squash(FindVoidMethodBody(bootstrap, "CreateComponents"))).Count;
            var inClass = call.Matches(Squash(bootstrap.Text)).Count;

            Assert.That(inCreate, Is.EqualTo(1), "CreateComponents で ChatRadialButton.ShowWhileTaskbarSitting() を呼ぶ回数");
            Assert.That(inClass, Is.EqualTo(1), "VRMateBootstrap 全体で ChatRadialButton.ShowWhileTaskbarSitting() を呼ぶ回数");
        }

        // ---- ハーネス: ボタン ----

        /// <summary>もとからあるボタンの id と 4 つの配列を写しておき、元に戻す。</summary>
        private sealed class SavedButton
        {
            private readonly Component _button;
            private readonly object _id;
            private readonly Dictionary<string, string[]> _arrays;

            public SavedButton(Component button)
            {
                _button = button;
                _id = Field("id").GetValue(button);
                _arrays = ArrayFields.ToDictionary(name => name, name => Copy(Get(button, name)));
            }

            public void Restore()
            {
                if (_button == null)
                {
                    return;
                }

                Field("id").SetValue(_button, _id);
                foreach (var pair in _arrays)
                {
                    Set(_button, pair.Key, Copy(pair.Value));
                }
            }
        }

        private static string[] Copy(string[] names)
        {
            return names == null ? null : (string[])names.Clone();
        }

        /// <summary>Assembly-CSharp の Xamin.Button。</summary>
        private static Type ButtonType()
        {
            var type = Type.GetType("Xamin.Button, Assembly-CSharp");
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に Xamin.Button が無い");
            return type;
        }

        private static FieldInfo Field(string name)
        {
            var field = ButtonType().GetField(name, BindingFlags.Instance | BindingFlags.Public);
            Assert.That(field, Is.Not.Null, "Xamin.Button に public の " + name + " が無い");
            return field;
        }

        private static string[] Get(Component button, string field)
        {
            return (string[])Field(field).GetValue(button);
        }

        private static void Set(Component button, string field, string[] names)
        {
            Field(field).SetValue(button, names);
            Assert.That(Get(button, field), Is.SameAs(names), "ハーネス: " + field + " を書けていない");
        }

        private static string[] Hide(Component button)
        {
            return Get(button, "hideIfAnimatorBool");
        }

        /// <summary>4 つの配列を 1 つの文字列にしたもの（比べる用）。null と空は区別する。</summary>
        private static string Snapshot(Component button)
        {
            return string.Join(" / ", ArrayFields.Select(name =>
            {
                var names = Get(button, name);
                return name + "=" + (names == null ? "null" : "[" + string.Join("|", names) + "]");
            }));
        }

        /// <summary>読み込まれているシーンにある Xamin.Button（非アクティブを含む）。</summary>
        private static List<Component> SceneButtons()
        {
            return Object.FindObjectsByType(ButtonType(), FindObjectsInactive.Include, FindObjectsSortMode.None).Cast<Component>().ToList();
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        /// <summary>
        /// id と hideIfAnimatorBool を持つ Xamin.Button を作る（RequireComponent で Image も付く）。
        /// hideIfStateName・showOnlyIfAnimatorBool・showOnlyIfStateName は、シーンのチャットのボタンと同じく空にする。
        /// </summary>
        private Component NewButton(string name, string id, string[] hideIfAnimatorBool, GameObject parent = null)
        {
            var go = NewObject(name);
            if (parent != null)
            {
                go.transform.SetParent(parent.transform, false);
            }

            var button = go.AddComponent(ButtonType());
            Assert.That(button, Is.Not.Null, "ハーネス: Xamin.Button を付けられない");
            Field("id").SetValue(button, id);
            Assert.That(Field("id").GetValue(button), Is.EqualTo(id), "ハーネス: id を書けていない");
            Set(button, "hideIfAnimatorBool", hideIfAnimatorBool);
            Set(button, "hideIfStateName", new string[0]);
            Set(button, "showOnlyIfAnimatorBool", new string[0]);
            Set(button, "showOnlyIfStateName", new string[0]);
            Assert.That(SceneButtons(), Has.Member(button), "ハーネス: 作ったボタンがシーンのボタンとして見つからない");
            return button;
        }

        // ---- ハーネス: ChatRadialButton ----

        /// <summary>VRMate.ChatRadialButton の public static int ShowWhileTaskbarSitting() を呼ぶ。</summary>
        private static int ShowWhileTaskbarSitting()
        {
            return Invoke(ShowMethod());
        }

        /// <summary>method を呼ぶ。中で投げた例外は、反射の包みを外してそのまま投げ直す。</summary>
        private static int Invoke(MethodInfo method)
        {
            try
            {
                return (int)method.Invoke(null, null);
            }
            catch (TargetInvocationException e)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        /// <summary>VRMate.ChatRadialButton の public static int ShowWhileTaskbarSitting()。無ければテストを失敗させる。</summary>
        private static MethodInfo ShowMethod()
        {
            var anchor = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");
            Assert.That(anchor, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い（Assembly-CSharp を読めない）");
            var type = anchor.Assembly.GetType("VRMate.ChatRadialButton");
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に VRMate.ChatRadialButton が無い");
            var method = type.GetMethod("ShowWhileTaskbarSitting", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "ChatRadialButton に public static ShowWhileTaskbarSitting() が無い");
            Assert.That(method.ReturnType, Is.EqualTo(typeof(int)), "ShowWhileTaskbarSitting の戻り値が int ではない");
            return method;
        }

        // ---- ハーネス: ソースの形 ----

        /// <summary>差し替え用の環境変数が指すファイルか、Assets からの相対パスのファイルを読み、コメントと文字列・文字リテラルの中身を除いたものを返す。</summary>
        private static string ReadCode(string overrideVariable, string relativePath, string className)
        {
            var overridePath = Environment.GetEnvironmentVariable(overrideVariable);
            var path = string.IsNullOrEmpty(overridePath) ? Path.Combine(Application.dataPath, relativePath) : overridePath;
            var fileName = Path.GetFileName(relativePath);
            Assert.That(File.Exists(path), Is.True, fileName + " が見つからない: " + path);

            var source = File.ReadAllText(path);
            Assert.That(source, Is.Not.Empty, fileName + " が空: " + path);

            var code = MaskCommentsAndLiterals(source);
            Assert.That(Regex.IsMatch(code, @"(?<![\w.])class\s+" + className + @"\b"), Is.True, fileName + " に " + className + " クラスが無い: " + path);
            return code;
        }

        /// <summary>コメントを空白に、文字列・文字リテラルの中身を _ に置き換える。長さと改行の位置は変えない。</summary>
        private static string MaskCommentsAndLiterals(string source)
        {
            var result = new StringBuilder(source.Length);
            var i = 0;
            while (i < source.Length)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (c == '/' && next == '/')
                {
                    while (i < source.Length && source[i] != '\n')
                    {
                        result.Append(source[i] == '\r' ? '\r' : ' ');
                        i++;
                    }

                    continue;
                }

                if (c == '/' && next == '*')
                {
                    var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    end = end < 0 ? source.Length : end + 2;
                    for (; i < end; i++)
                    {
                        result.Append(source[i] == '\n' || source[i] == '\r' ? source[i] : ' ');
                    }

                    continue;
                }

                var verbatim = (c == '@' && next == '"') || (c == '@' && next == '$' && i + 2 < source.Length && source[i + 2] == '"');
                if (verbatim)
                {
                    while (source[i] != '"')
                    {
                        result.Append(source[i]);
                        i++;
                    }

                    result.Append('"');
                    i++;
                    while (i < source.Length)
                    {
                        if (source[i] == '"' && i + 1 < source.Length && source[i + 1] == '"')
                        {
                            result.Append("__");
                            i += 2;
                            continue;
                        }

                        if (source[i] == '"')
                        {
                            result.Append('"');
                            i++;
                            break;
                        }

                        result.Append(source[i] == '\n' || source[i] == '\r' ? source[i] : '_');
                        i++;
                    }

                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    result.Append(c);
                    i++;
                    while (i < source.Length && source[i] != c && source[i] != '\n')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            result.Append("__");
                            i += 2;
                            continue;
                        }

                        result.Append('_');
                        i++;
                    }

                    if (i < source.Length && source[i] == c)
                    {
                        result.Append(c);
                        i++;
                    }

                    continue;
                }

                result.Append(c);
                i++;
            }

            return result.ToString();
        }

        /// <summary>空白を詰め（識別子どうしの間は 1 つ残す）、this. を除く。</summary>
        private static string Squash(string code)
        {
            var squashed = Regex.Replace(code, @"\s+", " ").Trim();
            squashed = Regex.Replace(squashed, @" ?([^\w\s]) ?", "$1");
            return Regex.Replace(squashed, @"(?<![\w.])this\.", string.Empty);
        }

        /// <summary>code[open] の開き括弧に対応する閉じ括弧の位置。見つからなければテストを失敗させる。</summary>
        private static int Matching(string code, int open)
        {
            var opener = code[open];
            var closer = opener == '{' ? '}' : opener == '(' ? ')' : ']';
            var depth = 0;
            for (var i = open; i < code.Length; i++)
            {
                if (code[i] == opener)
                {
                    depth++;
                }
                else if (code[i] == closer)
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }

            Assert.Fail("対応する閉じ括弧が見つからない: " + code.Substring(open, Math.Min(80, code.Length - open)));
            return -1;
        }

        /// <summary>ソースの一部（クラスの本文）。</summary>
        private sealed class Span
        {
            public Span(string text)
            {
                Text = text;
            }

            public string Text { get; }
        }

        /// <summary>class name の本文（{ と } の内側）。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static Span ClassBody(string code, string name)
        {
            var matches = new Regex(@"(?<![\w.])class\s+" + name + @"\b[^{;]*\{").Matches(code);
            Assert.That(matches.Count, Is.EqualTo(1), "class " + name + " の宣言がちょうど 1 つ見つからない");
            var open = matches[0].Index + matches[0].Length - 1;
            var close = Matching(code, open);
            return new Span(code.Substring(open + 1, close - open - 1));
        }

        /// <summary>scope の直下にある、戻り値が void で名前が name のメソッドの本文（{ } の内側）。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static string FindVoidMethodBody(Span scope, string name)
        {
            var declarations = new Regex(@"(?<![\w.])void\s+@?" + name + @"\s*\([^()]*\)\s*\{").Matches(scope.Text).Cast<Match>()
                .Where(m => Depth(scope.Text, m.Index) == 0)
                .ToList();
            Assert.That(declarations.Count, Is.EqualTo(1), "void " + name + "() の宣言（{ } の本文）がちょうど 1 つ見つからない");

            var open = declarations[0].Index + declarations[0].Length - 1;
            var close = Matching(scope.Text, open);
            return scope.Text.Substring(open + 1, close - open - 1);
        }

        /// <summary>text の先頭から位置 index までの { } の深さ。</summary>
        private static int Depth(string text, int index)
        {
            var depth = 0;
            for (var i = 0; i < index; i++)
            {
                depth += text[i] == '{' ? 1 : text[i] == '}' ? -1 : 0;
            }

            return depth;
        }
    }
}
