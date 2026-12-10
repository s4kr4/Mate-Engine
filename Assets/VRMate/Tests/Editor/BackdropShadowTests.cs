using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace VRMate.Tests
{
    /// <summary>
    /// アバターの背後の影を受ける板の描画を設定に合わせて出し入れする部品（BackdropShadow、Assembly-CSharp）と、本家のファイルに足す設定・トレイメニューを確かめる。
    /// 影を受ける板は、材質のシェーダー名が "Custom/TransparentShadow" と完全に一致する Renderer で、名前では探さない。
    /// BackdropShadow.FindReceivers() は、シーン内の Renderer（非アクティブを含む）のうち、sharedMaterials のどれかがそのシェーダーのものを 1 回ずつ返す。
    /// BackdropShadow.Apply(receivers, shown) は、渡された Renderer の enabled を shown にし、破棄済みのものは飛ばす。
    /// 渡されていない Renderer と、GameObject のアクティブ状態は変えない。
    /// BackdropShadow.Shown は SaveLoadHandler.Instance.data.backdropShadow で、SaveLoadHandler が無いときは true。
    /// BackdropShadow.Toggle() は、設定値を反転して SaveToDisk() で保存し、SaveLoadHandler が無いときは何もしない。
    /// 部品は Start で影を受ける板を探して保持し（1 つも無ければ "[VRMate] " で始まる警告を 1 回出す）、LateUpdate のたびに保持した板の enabled を Shown に合わせる。
    /// SettingsData.backdropShadow の既定は true で、この項目の無い settings.json を読んでも true。VRMateBootstrap は起動時に BackdropShadow を足す。
    /// トレイメニュー（SystemTray.BuildMenu）は、Restart MateEngine の行より前に、影が出ているとき "✔ Avatar Shadow"、消えているとき "✖ Avatar Shadow" の行を持ち、
    /// 選ぶと設定値が反転して保存される。エディターでは Restart MateEngine の行が出ないため、この行は Quit MateEngine の行より前にあることを確かめ、
    /// Restart MateEngine の行との順は SystemTray.cs のソースを読み（コメントを除き）、BuildMenu の中の文字列リテラルの順で調べる。
    /// asmdef から Assembly-CSharp は参照できないので、型は名前で取って反射で使う。EditMode では呼ばれない Unity のメッセージ（Start・LateUpdate）と private の BuildMenu も反射で呼ぶ。
    /// 開いているシーンに元からある影を受ける板は、テストの間だけ材質を差し替えて対象から外し、TearDown で元に戻す（シーンは保存しない）。
    /// 保存を確かめるテストは、SaveLoadHandler の保存先を一時フォルダのファイルに差し替え、実際の settings.json が変わらないことも確かめる。
    /// </summary>
    public class BackdropShadowTests
    {
        private const string ShadowShaderName = "Custom/TransparentShadow";
        private const string RowName = "Avatar Shadow";
        private const string ShownRow = "✔ Avatar Shadow";
        private const string HiddenRow = "✖ Avatar Shadow";
        private const string QuitRow = "Quit MateEngine";

        private const string BootstrapRelativePath = "VRMate/Runtime/VRMateBootstrap.cs";

        // テストからの差し替え用。ChatRadialButtonTests・ChatPanelPlacementTests と同じ変数で、VRMateBootstrap.cs を書き換えずに別のソースファイルを指せる
        private const string BootstrapOverrideVariable = "VRMATE_TEST_BOOTSTRAP_SOURCE";

        private const string TrayRelativePath = "MATE ENGINE - System Tray/SystemTray.cs";

        // テストからの差し替え用。検査の検出力を SystemTray.cs を書き換えずに確かめるため、別のソースファイルを指せる
        private const string TrayOverrideVariable = "VRMATE_TEST_SYSTEM_TRAY_SOURCE";

        private const string FolderPrefix = "vrmate-backdrop-shadow-tests-";

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly List<Object> _assets = new List<Object>();
        private readonly List<SavedRenderer> _setAside = new List<SavedRenderer>();

        private Shader _shadowShader;
        private Shader _otherShader;

        private bool _instanceSaved;
        private object _savedInstance;

        private bool _redirected;
        private object _savedFileName;
        private object _savedDataDir;
        private string _realSettingsPath;
        private string _realSettingsBefore;
        private string _folder;

        [SetUp]
        public void SetUp()
        {
            _shadowShader = Shader.Find(ShadowShaderName);
            Assert.That(_shadowShader, Is.Not.Null, "ハーネス: Shader.Find(\"" + ShadowShaderName + "\") で影を受けるシェーダーが見つからない");
            Assert.That(_shadowShader.name, Is.EqualTo(ShadowShaderName), "ハーネス: 見つかったシェーダーの名前");
            _otherShader = Shader.Find("Standard");
            Assert.That(_otherShader, Is.Not.Null, "ハーネス: Shader.Find(\"Standard\") が見つからない");

            // EditMode で開いているシーンに本家の影を受ける板（Shadow）があると、見つかる数が変わり、Apply でシーンの板も書き換わる。
            // テストの間は、もとからある板の影のシェーダーの材質を別の材質に差し替えて対象から外し、TearDown で材質と enabled を元に戻す
            var placeholder = NewMaterial(_otherShader, "Set aside (test)");
            foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var materials = renderer.sharedMaterials;
                if (!materials.Any(IsShadowMaterial))
                {
                    continue;
                }

                _setAside.Add(new SavedRenderer(renderer));
                renderer.sharedMaterials = materials.Select(material => IsShadowMaterial(material) ? placeholder : material).ToArray();
            }

            var remaining = SceneShadowRenderers();
            Assert.That(remaining, Is.Empty, "ハーネス: もとからある影を受ける板を対象から外せていない: " + string.Join(", ", remaining.Select(r => r.name)));
            TestContext.WriteLine("ハーネス: もとからある影を受ける板を " + _setAside.Count + " 個対象から外した: " + string.Join(", ", _setAside.Select(saved => saved.Name)));

            // EditMode では SaveLoadHandler.Awake が走らないので Instance は無いのが普通だが、あれば退避して、テストの既定は「無い」にする
            _savedInstance = InstanceProperty().GetValue(null);
            _instanceSaved = true;
            SetInstance(null);
        }

        [TearDown]
        public void TearDown()
        {
            for (var i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            foreach (var saved in _setAside)
            {
                saved.Restore();
            }

            if (_instanceSaved)
            {
                SetInstance(_savedInstance);
                _instanceSaved = false;
                _savedInstance = null;
            }

            var realSettingsChanged = false;
            var realSettingsAfter = string.Empty;
            if (_redirected)
            {
                HandlerStaticField("fileName").SetValue(null, _savedFileName);
                HandlerStaticField("customDataDir").SetValue(null, _savedDataDir);
                _redirected = false;
                realSettingsAfter = Describe(_realSettingsPath);
                realSettingsChanged = realSettingsAfter != _realSettingsBefore;
            }

            foreach (var asset in _assets)
            {
                if (asset != null)
                {
                    Object.DestroyImmediate(asset);
                }
            }

            DeleteFolder();

            var notRestored = _setAside.Where(saved => !saved.IsRestored()).Select(saved => saved.Name).ToList();
            _created.Clear();
            _assets.Clear();
            _setAside.Clear();

            Assert.That(notRestored, Is.Empty, "ハーネス: もとからある影を受ける板の材質・enabled を元に戻せていない");
            Assert.That(realSettingsChanged, Is.False, "実際の settings.json が変わった: " + _realSettingsPath + "\n  前: " + _realSettingsBefore + "\n  後: " + realSettingsAfter);
        }

        // ---- 影を受ける板を探す（FindReceivers） ----

        /// <summary>影のシェーダーの材質を持つ Renderer が 1 つも無いとき（ほかの Renderer はある）、空の一覧を返す。</summary>
        [Test]
        public void FindReceivers_ReturnsEmptyList_WhenNoRendererHasShadowShader()
        {
            // Arrange
            NewRenderer("Other", NewMaterial(_otherShader));

            // Act
            var found = FindReceivers();

            // Assert
            Assert.That(found, Is.Not.Null.And.Empty);
        }

        /// <summary>影のシェーダーの材質を持つ Renderer が 1 つだけあるとき、その Renderer だけを返し、ほかのシェーダーの Renderer は返さない。</summary>
        [Test]
        public void FindReceivers_ReturnsOnlyRendererWithShadowShader()
        {
            // Arrange
            var receiver = NewRenderer("Shadow", ShadowMaterial());
            NewRenderer("Other", NewMaterial(_otherShader));

            // Act
            var found = FindReceivers();

            // Assert
            Assert.That(found, Is.EquivalentTo(new[] { receiver }));
        }

        /// <summary>
        /// 非アクティブな GameObject の Renderer（MeshRenderer）と、非アクティブな親の下の Renderer（SkinnedMeshRenderer）も、
        /// 影のシェーダーの材質を持っていれば返す。
        /// </summary>
        [Test]
        public void FindReceivers_IncludesInactiveReceivers()
        {
            // Arrange
            var inactive = NewRenderer("Shadow (inactive)", ShadowMaterial());
            inactive.gameObject.SetActive(false);
            var parent = NewObject("Parent (inactive)");
            parent.SetActive(false);
            var underInactiveParent = NewRenderer<SkinnedMeshRenderer>("Shadow (under inactive parent)", new[] { ShadowMaterial() }, parent);
            Assert.That(inactive.gameObject.activeInHierarchy || underInactiveParent.gameObject.activeInHierarchy, Is.False, "ハーネス: Renderer が非アクティブになっていない");
            Assert.That(underInactiveParent.gameObject.activeSelf, Is.True, "ハーネス: 親だけが非アクティブになっていない");

            // Act
            var found = FindReceivers();

            // Assert
            Assert.That(found, Is.EquivalentTo(new Renderer[] { inactive, underInactiveParent }));
        }

        /// <summary>
        /// 複数の材質のうち 1 つでも影のシェーダーのものなら返す（[別のシェーダー, 影]・[null, 影]・[影, 影]）。同じ Renderer は 1 回だけ返す。
        /// </summary>
        [Test]
        public void FindReceivers_IncludesRendererWhoseAnyMaterialHasShadowShader_Once()
        {
            // Arrange
            var otherThenShadow = NewRenderer("Other + Shadow", NewMaterial(_otherShader), ShadowMaterial());
            var nullThenShadow = NewRenderer("null + Shadow", null, ShadowMaterial());
            var shadowTwice = NewRenderer("Shadow + Shadow", ShadowMaterial(), ShadowMaterial());

            // Act
            var found = FindReceivers();

            // Assert
            Assert.That(found, Is.EquivalentTo(new[] { otherThenShadow, nullThenShadow, shadowTwice }));
            Assert.That(found, Is.Unique, "同じ Renderer を 2 回以上返した");
        }

        /// <summary>
        /// 材質が 1 つも無い・null だけ・別のシェーダーだけ・別のシェーダーと null の Renderer は返さず、例外も出さない。
        /// </summary>
        [Test]
        public void FindReceivers_SkipsRenderersWithoutShadowMaterial()
        {
            // Arrange
            var empty = NewRenderer("No materials");
            NewRenderer("null only", new Material[] { null });
            NewRenderer("Other only", NewMaterial(_otherShader));
            NewRenderer("Other + null", NewMaterial(_otherShader), null);
            var receiver = NewRenderer("Shadow", ShadowMaterial());
            Assert.That(empty.sharedMaterials, Is.Empty, "ハーネス: 材質の無い Renderer になっていない");

            // Act
            List<Renderer> found = null;
            Assert.DoesNotThrow(() => found = FindReceivers());

            // Assert
            Assert.That(found, Is.EquivalentTo(new[] { receiver }));
        }

        /// <summary>
        /// シェーダー名は大文字小文字を区別して完全一致で比べる。custom/transparentshadow・CUSTOM/TRANSPARENTSHADOW・
        /// Custom/TransparentShadowCaster・Custom/Transparent・Hidden/Custom/TransparentShadow のシェーダーの Renderer は返さない。
        /// </summary>
        [Test]
        public void FindReceivers_MatchesShaderNameExactly()
        {
            // Arrange
            var lookalikes = new[]
            {
                "custom/transparentshadow",
                "CUSTOM/TRANSPARENTSHADOW",
                "Custom/TransparentShadowCaster",
                "Custom/Transparent",
                "Hidden/Custom/TransparentShadow",
            };
            foreach (var name in lookalikes)
            {
                NewRenderer("Lookalike '" + name + "'", NewMaterial(NewShader(name)));
            }

            var receiver = NewRenderer("Shadow", ShadowMaterial());

            // Act
            var found = FindReceivers();

            // Assert
            var wrong = found.Where(renderer => renderer != receiver).Select(renderer => renderer.name).ToList();
            Assert.That(wrong, Is.Empty, "シェーダー名が完全に一致しない Renderer を返した");
            Assert.That(found, Is.EquivalentTo(new[] { receiver }), "ハーネス: 影のシェーダーの Renderer は返す");
        }

        // ---- 描画の出し入れ（Apply） ----

        /// <summary>Apply(receivers, false) は、渡された Renderer（0・1・2 個。2 個目は非アクティブ）をすべて無効にする。</summary>
        [Test]
        public void ApplyFalse_DisablesEveryGivenReceiver([Values(0, 1, 2)] int count)
        {
            // Arrange
            var receivers = NewReceivers(count, true);

            // Act
            Assert.DoesNotThrow(() => Apply(receivers, false));

            // Assert
            Assert.That(receivers.Select(renderer => renderer.enabled), Is.All.False);
        }

        /// <summary>Apply(receivers, true) は、渡された Renderer（0・1・2 個。2 個目は非アクティブ）をすべて有効にする。</summary>
        [Test]
        public void ApplyTrue_EnablesEveryGivenReceiver([Values(0, 1, 2)] int count)
        {
            // Arrange
            var receivers = NewReceivers(count, false);

            // Act
            Assert.DoesNotThrow(() => Apply(receivers, true));

            // Assert
            Assert.That(receivers.Select(renderer => renderer.enabled), Is.All.True);
        }

        /// <summary>
        /// Apply は渡されていない Renderer の enabled を変えない。影のシェーダーの材質を持つものでも、有効なものは Apply(false) の後も有効、
        /// 無効なものは Apply(true) の後も無効のまま。
        /// </summary>
        [Test]
        public void Apply_DoesNotChangeRenderersNotGiven()
        {
            // Arrange
            var given = NewRenderer("Given", ShadowMaterial());
            var enabledOther = NewRenderer("Not given (enabled)", ShadowMaterial());
            var disabledOther = NewRenderer("Not given (disabled)", ShadowMaterial());
            var plain = NewRenderer("Not given (other shader)", NewMaterial(_otherShader));
            disabledOther.enabled = false;

            // Act
            Apply(new List<Renderer> { given }, false);
            var givenAfterHide = given.enabled;
            var enabledAfterHide = enabledOther.enabled;
            var plainAfterHide = plain.enabled;
            Apply(new List<Renderer> { given }, true);

            // Assert
            Assert.That(givenAfterHide, Is.False, "ハーネス: 渡した Renderer は Apply(false) で無効になる");
            Assert.That(given.enabled, Is.True, "ハーネス: 渡した Renderer は Apply(true) で有効になる");
            Assert.That(enabledAfterHide, Is.True, "渡していない有効な Renderer（Apply(false) の後）");
            Assert.That(plainAfterHide, Is.True, "渡していない別のシェーダーの Renderer（Apply(false) の後）");
            Assert.That(disabledOther.enabled, Is.False, "渡していない無効な Renderer（Apply(true) の後）");
            Assert.That(enabledOther.enabled, Is.True, "渡していない有効な Renderer（Apply(true) の後）");
        }

        /// <summary>
        /// Apply は、渡された Renderer の GameObject のアクティブ状態を変えない。アクティブなもの・非アクティブなもの・非アクティブな親の下のものは、
        /// Apply(false) の後も Apply(true) の後も、activeSelf・activeInHierarchy が元のまま。
        /// </summary>
        [Test]
        public void Apply_DoesNotChangeActiveStateOfReceivers()
        {
            // Arrange
            var active = NewRenderer("Active", ShadowMaterial());
            var inactive = NewRenderer("Inactive", ShadowMaterial());
            inactive.gameObject.SetActive(false);
            var parent = NewObject("Parent (inactive)");
            parent.SetActive(false);
            var underInactiveParent = NewRenderer<MeshRenderer>("Under inactive parent", new[] { ShadowMaterial() }, parent);
            var receivers = new List<Renderer> { active, inactive, underInactiveParent };
            var before = receivers.Select(ActiveState).ToList();

            // Act
            Apply(receivers, false);
            var afterHide = receivers.Select(ActiveState).ToList();
            var enabledAfterHide = receivers.Select(renderer => renderer.enabled).ToList();
            Apply(receivers, true);
            var afterShow = receivers.Select(ActiveState).ToList();

            // Assert
            Assert.That(enabledAfterHide, Is.All.False, "ハーネス: 渡した Renderer は Apply(false) で無効になる");
            Assert.That(receivers.Select(renderer => renderer.enabled), Is.All.True, "ハーネス: 渡した Renderer は Apply(true) で有効になる");
            Assert.That(before, Is.EqualTo(new[] { "self=True hierarchy=True", "self=False hierarchy=False", "self=True hierarchy=False" }), "ハーネス: 元のアクティブ状態");
            Assert.That(afterHide, Is.EqualTo(before), "Apply(false) の後のアクティブ状態");
            Assert.That(afterShow, Is.EqualTo(before), "Apply(true) の後のアクティブ状態");
        }

        /// <summary>
        /// Apply は、破棄済みの Renderer（GameObject ごと破棄・Renderer だけ破棄）が先頭・途中・末尾に混ざっていても例外を出さず、残りの Renderer を処理する。
        /// </summary>
        [Test]
        public void Apply_SkipsDestroyedReceiversAndHandlesTheRest()
        {
            // Arrange
            var first = DestroyedReceiver("Destroyed first", true);
            var alive1 = NewRenderer("Alive 1", ShadowMaterial());
            var middle = DestroyedReceiver("Destroyed middle", false);
            var alive2 = NewRenderer("Alive 2", ShadowMaterial());
            var last = DestroyedReceiver("Destroyed last", true);
            var receivers = new List<Renderer> { first, alive1, middle, alive2, last };

            // Act
            Assert.DoesNotThrow(() => Apply(receivers, false), "Apply(false)");
            var afterHide = new[] { alive1.enabled, alive2.enabled };
            Assert.DoesNotThrow(() => Apply(receivers, true), "Apply(true)");
            var afterShow = new[] { alive1.enabled, alive2.enabled };

            // Assert
            Assert.That(afterHide, Is.All.False, "Apply(false) の後の、破棄されていない Renderer");
            Assert.That(afterShow, Is.All.True, "Apply(true) の後の、破棄されていない Renderer");
        }

        // ---- 設定値（Shown・Toggle） ----

        /// <summary>SaveLoadHandler が無いとき、Shown は true（影は出す）。</summary>
        [Test]
        public void Shown_IsTrue_WithoutSaveLoadHandler()
        {
            Assert.That(InstanceProperty().GetValue(null), Is.Null, "ハーネス: SaveLoadHandler.Instance が null になっていない");

            Assert.That(Shown(), Is.True);
        }

        /// <summary>SaveLoadHandler があるとき、Shown は設定値 backdropShadow と等しい。</summary>
        [Test]
        public void Shown_EqualsBackdropShadowSetting([Values(true, false)] bool setting)
        {
            // Arrange
            NewSaveLoadHandler(setting);

            // Act
            var shown = Shown();

            // Assert
            Assert.That(shown, Is.EqualTo(setting));
        }

        /// <summary>SaveLoadHandler が無いとき、Toggle() は例外を出さず何もしない（Shown は true のまま）。</summary>
        [Test]
        public void Toggle_DoesNothing_WithoutSaveLoadHandler()
        {
            // Arrange
            var toggle = ToggleMethod();

            // Act
            Assert.DoesNotThrow(() => Invoke(toggle, null));

            // Assert
            Assert.That(InstanceProperty().GetValue(null), Is.Null, "SaveLoadHandler.Instance");
            Assert.That(Shown(), Is.True, "Shown");
        }

        /// <summary>
        /// SaveLoadHandler があるとき、Toggle() は設定値 backdropShadow を反転して settings.json に保存する（true → false → true の 2 回とも）。
        /// </summary>
        [Test]
        public void Toggle_FlipsSettingAndSavesIt()
        {
            // Arrange
            var handler = NewSaveLoadHandler(true);
            var path = RedirectSettingsFile(handler);
            var toggle = ToggleMethod();

            // Act
            Invoke(toggle, null);
            var settingAfterFirst = BackdropShadowSetting(handler);
            var savedAfterFirst = SavedBackdropShadow(path);
            Invoke(toggle, null);
            var settingAfterSecond = BackdropShadowSetting(handler);
            var savedAfterSecond = SavedBackdropShadow(path);

            // Assert
            Assert.That(settingAfterFirst, Is.False, "1 回目の後の設定値");
            Assert.That(savedAfterFirst, Is.EqualTo("False"), "1 回目の後に保存された backdropShadow");
            Assert.That(settingAfterSecond, Is.True, "2 回目の後の設定値");
            Assert.That(savedAfterSecond, Is.EqualTo("True"), "2 回目の後に保存された backdropShadow");
        }

        // ---- 部品（Start・LateUpdate） ----

        /// <summary>
        /// 部品は Start で見つけた影を受ける板の enabled を、LateUpdate のたびに設定値に合わせる（false なら無効、true に変えた次の LateUpdate で有効、false に戻せば無効）。
        /// </summary>
        [Test]
        public void Component_MatchesReceiversToSettingEveryLateUpdate()
        {
            // Arrange
            var receiver = NewRenderer("Shadow", ShadowMaterial());
            var inactive = NewRenderer("Shadow (inactive)", ShadowMaterial());
            inactive.gameObject.SetActive(false);
            var handler = NewSaveLoadHandler(false);
            var component = NewBackdropShadow();
            SendMessage(component, "Start");

            // Act
            SendMessage(component, "LateUpdate");
            var afterHidden = new[] { receiver.enabled, inactive.enabled };
            SetBackdropShadow(handler, true);
            SendMessage(component, "LateUpdate");
            var afterShown = new[] { receiver.enabled, inactive.enabled };
            SetBackdropShadow(handler, false);
            SendMessage(component, "LateUpdate");
            var afterHiddenAgain = new[] { receiver.enabled, inactive.enabled };

            // Assert
            Assert.That(afterHidden, Is.All.False, "設定値が false の LateUpdate の後");
            Assert.That(afterShown, Is.All.True, "設定値を true にした LateUpdate の後");
            Assert.That(afterHiddenAgain, Is.All.False, "設定値を false に戻した LateUpdate の後");
        }

        /// <summary>SaveLoadHandler が無いとき、部品は LateUpdate で、無効になっていた影を受ける板を有効にする。</summary>
        [Test]
        public void Component_ShowsReceivers_WithoutSaveLoadHandler()
        {
            // Arrange
            var receiver = NewRenderer("Shadow", ShadowMaterial());
            receiver.enabled = false;
            var component = NewBackdropShadow();
            SendMessage(component, "Start");

            // Act
            SendMessage(component, "LateUpdate");

            // Assert
            Assert.That(receiver.enabled, Is.True);
        }

        /// <summary>影を受ける板が 1 つも無いとき、部品は Start で "[VRMate] " で始まる警告を 1 回だけ出し、その後の LateUpdate では例外も警告も出さない。</summary>
        [Test]
        public void Component_WarnsOnce_WhenNoReceiver()
        {
            // Arrange
            NewRenderer("Other", NewMaterial(_otherShader));
            var component = NewBackdropShadow();
            var warnings = new List<string>();
            Application.LogCallback collect = (message, stackTrace, type) =>
            {
                if (type == LogType.Warning && message.StartsWith("[VRMate] ", StringComparison.Ordinal))
                {
                    warnings.Add(message);
                }
            };
            LogAssert.Expect(LogType.Warning, new Regex(@"^\[VRMate\] "));

            // Act
            Application.logMessageReceived += collect;
            try
            {
                SendMessage(component, "Start");
                Assert.DoesNotThrow(() => SendMessage(component, "LateUpdate"), "1 回目の LateUpdate");
                Assert.DoesNotThrow(() => SendMessage(component, "LateUpdate"), "2 回目の LateUpdate");
            }
            finally
            {
                Application.logMessageReceived -= collect;
            }

            // Assert
            Assert.That(warnings.Count, Is.EqualTo(1), "[VRMate] で始まる警告の数:\n  " + string.Join("\n  ", warnings));
        }

        /// <summary>影を受ける板があるとき、部品は Start でも LateUpdate でも "[VRMate] " で始まる警告を出さない。</summary>
        [Test]
        public void Component_DoesNotWarn_WhenReceiverExists()
        {
            // Arrange
            var receiver = NewRenderer("Shadow", ShadowMaterial());
            receiver.enabled = false;
            var component = NewBackdropShadow();
            var warnings = new List<string>();
            Application.LogCallback collect = (message, stackTrace, type) =>
            {
                if (type == LogType.Warning && message.StartsWith("[VRMate] ", StringComparison.Ordinal))
                {
                    warnings.Add(message);
                }
            };

            // Act
            Application.logMessageReceived += collect;
            try
            {
                SendMessage(component, "Start");
                SendMessage(component, "LateUpdate");
            }
            finally
            {
                Application.logMessageReceived -= collect;
            }

            // Assert
            Assert.That(receiver.enabled, Is.True, "ハーネス: 部品が板を見つけて LateUpdate で有効にしている");
            Assert.That(warnings, Is.Empty, "[VRMate] で始まる警告");
        }

        // ---- 設定の項目（SettingsData） ----

        /// <summary>新しく作った SettingsData の backdropShadow は true。</summary>
        [Test]
        public void SettingsData_BackdropShadowIsTrueByDefault()
        {
            var data = Activator.CreateInstance(SettingsType());

            Assert.That(BackdropShadowField().GetValue(data), Is.EqualTo(true));
        }

        /// <summary>
        /// backdropShadow の無い settings.json（手で編集した CRLF・字下げの文書、空のオブジェクト）を Newtonsoft.Json で SettingsData に読むと、backdropShadow は true。
        /// </summary>
        [Test]
        public void SettingsData_ReadsTrue_FromSettingsWithoutTheKey()
        {
            // Arrange
            const string handEdited = "{\r\n  \"windowSizeState\": 0,\r\n  \"hasWindowPosition\": true,\r\n  \"windowPositionX\": 120.5,\r\n"
                + "\t\"graphicsQualityLevel\": 2,\r\n  \"enableDancing\": false,\r\n  \"lightIntensities\": {\r\n    \"Avatar Light\": 0.8\r\n  },\r\n"
                + "  \"settingsVersion\": 1\r\n}\r\n";

            // Act
            var fromHandEdited = JsonConvert.DeserializeObject(handEdited, SettingsType());
            var fromEmpty = JsonConvert.DeserializeObject("{}", SettingsType());

            // Assert
            Assert.That(SettingsType().GetField("graphicsQualityLevel").GetValue(fromHandEdited), Is.EqualTo(2), "ハーネス: 文書のほかの項目は読めている");
            Assert.That(SettingsType().GetField("enableDancing").GetValue(fromHandEdited), Is.EqualTo(false), "ハーネス: 文書のほかの項目は読めている");
            Assert.That(BackdropShadowField().GetValue(fromHandEdited), Is.EqualTo(true), "手で編集した文書");
            Assert.That(BackdropShadowField().GetValue(fromEmpty), Is.EqualTo(true), "空のオブジェクト");
        }

        /// <summary>settings.json に backdropShadow が書かれていれば、その値（true・false）を読む。</summary>
        [Test]
        public void SettingsData_ReadsBackdropShadow_WhenWritten([Values(true, false)] bool written)
        {
            var json = "{\r\n  \"graphicsQualityLevel\": 2,\r\n  \"backdropShadow\": " + (written ? "true" : "false") + "\r\n}\r\n";

            var data = JsonConvert.DeserializeObject(json, SettingsType());

            Assert.That(BackdropShadowField().GetValue(data), Is.EqualTo(written));
        }

        // ---- 起動時に足す（VRMateBootstrap） ----

        /// <summary>起動時の VRMateBootstrap は、CreateComponents で VRMate のルートに AddComponent&lt;BackdropShadow&gt;() を 1 回だけ呼ぶ。</summary>
        [Test]
        public void Bootstrap_AddsOneBackdropShadowInCreateComponents()
        {
            var bootstrap = ClassBody(ReadCode(BootstrapOverrideVariable, BootstrapRelativePath, "VRMateBootstrap"), "VRMateBootstrap");
            var add = new Regex(@"(?<![\w@])root\.AddComponent<(?:global::)?(?:VRMate\.)?BackdropShadow>\(\)");
            var anyAdd = new Regex(@"(?<![\w@])AddComponent<(?:global::)?(?:VRMate\.)?BackdropShadow>\(\)");

            var inCreate = add.Matches(Squash(FindMethodBody(bootstrap, "CreateComponents"))).Count;
            var inClass = anyAdd.Matches(Squash(bootstrap.Text)).Count;

            Assert.That(inCreate, Is.EqualTo(1), "CreateComponents で root.AddComponent<BackdropShadow>() を呼ぶ回数");
            Assert.That(inClass, Is.EqualTo(1), "VRMateBootstrap 全体で AddComponent<BackdropShadow>() を呼ぶ回数");
        }

        // ---- トレイメニュー（SystemTray.BuildMenu） ----

        /// <summary>影が出ている設定のとき、トレイメニューは "✔ Avatar Shadow" の行を 1 つ持ち、Quit MateEngine の行より前にある。</summary>
        [Test]
        public void TrayMenu_HasCheckedRow_WhenShadowIsShown()
        {
            // Arrange
            NewSaveLoadHandler(true);

            // Act
            var menu = Menu();

            // Assert
            var row = ShadowRow(menu);
            Assert.That(menu[row].Label, Is.EqualTo(ShownRow));
            Assert.That(row, Is.LessThan(RowIndex(menu, QuitRow)), "Quit MateEngine の行より前にある");
        }

        /// <summary>影が消えている設定のとき、トレイメニューは "✖ Avatar Shadow" の行を 1 つ持ち、Quit MateEngine の行より前にある。</summary>
        [Test]
        public void TrayMenu_HasCrossedRow_WhenShadowIsHidden()
        {
            // Arrange
            NewSaveLoadHandler(false);

            // Act
            var menu = Menu();

            // Assert
            var row = ShadowRow(menu);
            Assert.That(menu[row].Label, Is.EqualTo(HiddenRow));
            Assert.That(row, Is.LessThan(RowIndex(menu, QuitRow)), "Quit MateEngine の行より前にある");
        }

        /// <summary>SaveLoadHandler が無いとき、トレイメニューは "✔ Avatar Shadow" の行を持ち、選んでも例外を出さない。</summary>
        [Test]
        public void TrayMenu_HasCheckedRow_WithoutSaveLoadHandler()
        {
            var menu = Menu();

            var row = ShadowRow(menu);
            Assert.That(menu[row].Label, Is.EqualTo(ShownRow));
            Assert.DoesNotThrow(() => menu[row].Select());
            Assert.That(ShadowLabel(Menu()), Is.EqualTo(ShownRow), "選んだ後に組み立て直したメニュー");
        }

        /// <summary>
        /// トレイメニューの Avatar Shadow の行を選ぶと、設定値 backdropShadow が反転して settings.json に保存され、組み立て直したメニューの印も変わる
        /// （✔ → ✖ → ✔）。
        /// </summary>
        [Test]
        public void TrayMenu_SelectingRow_FlipsSettingAndSavesIt()
        {
            // Arrange
            var handler = NewSaveLoadHandler(true);
            var path = RedirectSettingsFile(handler);
            var menu = Menu();

            // Act
            menu[ShadowRow(menu)].Select();
            var settingAfterFirst = BackdropShadowSetting(handler);
            var savedAfterFirst = SavedBackdropShadow(path);
            var labelAfterFirst = ShadowLabel(Menu());
            var rebuilt = Menu();
            rebuilt[ShadowRow(rebuilt)].Select();
            var settingAfterSecond = BackdropShadowSetting(handler);
            var savedAfterSecond = SavedBackdropShadow(path);
            var labelAfterSecond = ShadowLabel(Menu());

            // Assert
            Assert.That(settingAfterFirst, Is.False, "1 回目に選んだ後の設定値");
            Assert.That(savedAfterFirst, Is.EqualTo("False"), "1 回目に選んだ後に保存された backdropShadow");
            Assert.That(labelAfterFirst, Is.EqualTo(HiddenRow), "1 回目に選んだ後の行");
            Assert.That(settingAfterSecond, Is.True, "2 回目に選んだ後の設定値");
            Assert.That(savedAfterSecond, Is.EqualTo("True"), "2 回目に選んだ後に保存された backdropShadow");
            Assert.That(labelAfterSecond, Is.EqualTo(ShownRow), "2 回目に選んだ後の行");
        }

        /// <summary>
        /// SystemTray.cs の BuildMenu では、"Avatar Shadow" を含む文字列リテラルがちょうど 1 つあり、"Restart MateEngine" の文字列リテラルより前に書かれている
        /// （コメントの中は数えない）。
        /// </summary>
        [Test]
        public void TraySource_PutsAvatarShadowRowBeforeRestartRow()
        {
            var source = ReadSource(TrayOverrideVariable, TrayRelativePath);
            var code = MaskCommentsAndLiterals(source, false);
            var withLiterals = MaskCommentsAndLiterals(source, true);
            Assert.That(withLiterals.Length, Is.EqualTo(code.Length), "ハーネス: 2 つの写しの長さが揃っていない");
            var tray = ClassBody(code, "SystemTray");
            var range = FindMethodRange(tray, "BuildMenu");
            var body = withLiterals.Substring(tray.Offset + range.Start, range.Length);

            var shadow = Regex.Matches(body, "\"[^\"\\n]*" + RowName + "[^\"\\n]*\"").Cast<Match>().ToList();
            var restart = Regex.Matches(body, "\"Restart MateEngine\"").Cast<Match>().ToList();

            Assert.That(restart.Count, Is.EqualTo(1), "ハーネス: BuildMenu の \"Restart MateEngine\" の文字列リテラルの数:\n  " + body);
            Assert.That(shadow.Count, Is.EqualTo(1), "BuildMenu の \"" + RowName + "\" を含む文字列リテラルの数:\n  " + body);
            Assert.That(shadow[0].Index, Is.LessThan(restart[0].Index), "\"" + RowName + "\" の行が \"Restart MateEngine\" の行より前に書かれていない:\n  " + body);
        }

        // ---- ハーネス: シーンの Renderer ----

        /// <summary>もとからある Renderer の材質と enabled を写しておき、元に戻す。</summary>
        private sealed class SavedRenderer
        {
            private readonly Renderer _renderer;
            private readonly Material[] _materials;
            private readonly bool _enabled;

            public SavedRenderer(Renderer renderer)
            {
                _renderer = renderer;
                _materials = renderer.sharedMaterials;
                _enabled = renderer.enabled;
                Name = renderer.name;
            }

            public string Name { get; }

            public void Restore()
            {
                if (_renderer == null)
                {
                    return;
                }

                _renderer.sharedMaterials = _materials;
                _renderer.enabled = _enabled;
            }

            public bool IsRestored()
            {
                return _renderer != null && _renderer.sharedMaterials.SequenceEqual(_materials) && _renderer.enabled == _enabled;
            }
        }

        private static bool IsShadowMaterial(Material material)
        {
            return material != null && material.shader != null && material.shader.name == ShadowShaderName;
        }

        /// <summary>読み込まれているシーンにある、影のシェーダーの材質を持つ Renderer（非アクティブを含む）。ハーネスが自分で数える。</summary>
        private static List<Renderer> SceneShadowRenderers()
        {
            return Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Where(renderer => renderer.sharedMaterials.Any(IsShadowMaterial))
                .ToList();
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _created.Add(go);
            return go;
        }

        private Material NewMaterial(Shader shader, string name = null)
        {
            var material = new Material(shader) { name = name ?? shader.name + " (test)" };
            _assets.Add(material);
            Assert.That(material.shader, Is.SameAs(shader), "ハーネス: 材質のシェーダーが " + shader.name + " になっていない");
            return material;
        }

        private Material ShadowMaterial()
        {
            return NewMaterial(_shadowShader);
        }

        /// <summary>名前が name のシェーダーをメモリ上に作る（アセットにはしない）。</summary>
        private Shader NewShader(string name)
        {
            var shader = ShaderUtil.CreateShaderAsset("Shader \"" + name + "\" { SubShader { Pass { } } }");
            Assert.That(shader, Is.Not.Null, "ハーネス: シェーダー " + name + " を作れない");
            _assets.Add(shader);
            Assert.That(shader.name, Is.EqualTo(name), "ハーネス: 作ったシェーダーの名前");
            return shader;
        }

        private Renderer NewRenderer(string name, params Material[] materials)
        {
            return NewRenderer<MeshRenderer>(name, materials ?? new Material[] { null });
        }

        private T NewRenderer<T>(string name, Material[] materials, GameObject parent = null) where T : Renderer
        {
            var go = NewObject(name);
            if (parent != null)
            {
                go.transform.SetParent(parent.transform, false);
            }

            var renderer = go.AddComponent<T>();
            renderer.sharedMaterials = materials;
            Assert.That(renderer.sharedMaterials, Is.EqualTo(materials), "ハーネス: " + name + " の材質を書けていない");
            Assert.That(renderer.enabled, Is.True, "ハーネス: 作った Renderer が有効でない");
            return renderer;
        }

        /// <summary>影のシェーダーの Renderer を count 個作る。2 個目は非アクティブな GameObject に置く。enabled は enabled にする。</summary>
        private List<Renderer> NewReceivers(int count, bool enabled)
        {
            var receivers = new List<Renderer>();
            for (var i = 0; i < count; i++)
            {
                var receiver = NewRenderer("Shadow " + (i + 1), ShadowMaterial());
                if (i == 1)
                {
                    receiver.gameObject.SetActive(false);
                }

                receiver.enabled = enabled;
                receivers.Add(receiver);
            }

            Assert.That(receivers.Select(renderer => renderer.enabled), Is.All.EqualTo(enabled), "ハーネス: 最初の enabled");
            return receivers;
        }

        /// <summary>影のシェーダーの Renderer を作って破棄したもの（Unity の null）。wholeObject なら GameObject ごと、そうでなければ Renderer だけを破棄する。</summary>
        private Renderer DestroyedReceiver(string name, bool wholeObject)
        {
            var renderer = NewRenderer(name, ShadowMaterial());
            if (wholeObject)
            {
                Object.DestroyImmediate(renderer.gameObject);
            }
            else
            {
                Object.DestroyImmediate(renderer);
            }

            Assert.That(renderer == null, Is.True, "ハーネス: " + name + " が破棄されていない");
            Assert.That(ReferenceEquals(renderer, null), Is.False, "ハーネス: " + name + " の参照そのものは残っている");
            return renderer;
        }

        private static string ActiveState(Renderer renderer)
        {
            return "self=" + renderer.gameObject.activeSelf + " hierarchy=" + renderer.gameObject.activeInHierarchy;
        }

        // ---- ハーネス: BackdropShadow ----

        /// <summary>Assembly-CSharp の名前が fullName の型。無ければテストを失敗させる。</summary>
        private static Type GameType(string fullName)
        {
            var anchor = Type.GetType("VRMate.WalkPlayer, Assembly-CSharp");
            Assert.That(anchor, Is.Not.Null, "Assembly-CSharp に VRMate.WalkPlayer が無い（Assembly-CSharp を読めない）");
            var type = anchor.Assembly.GetType(fullName);
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に " + fullName + " が無い");
            return type;
        }

        private static Type BackdropType()
        {
            var type = GameType("VRMate.BackdropShadow");
            Assert.That(typeof(MonoBehaviour).IsAssignableFrom(type), Is.True, "VRMate.BackdropShadow が MonoBehaviour ではない");
            return type;
        }

        /// <summary>BackdropShadow.FindReceivers()（public static List&lt;Renderer&gt;）を呼ぶ。</summary>
        private static List<Renderer> FindReceivers()
        {
            var method = BackdropType().GetMethod("FindReceivers", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "BackdropShadow に public static FindReceivers() が無い");
            Assert.That(method.ReturnType, Is.EqualTo(typeof(List<Renderer>)), "FindReceivers の戻り値が List<Renderer> ではない");
            return (List<Renderer>)Invoke(method, null);
        }

        /// <summary>BackdropShadow.Apply(IEnumerable&lt;Renderer&gt;, bool)（public static）を呼ぶ。</summary>
        private static void Apply(List<Renderer> receivers, bool shown)
        {
            var method = BackdropType().GetMethod("Apply", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(IEnumerable<Renderer>), typeof(bool) }, null);
            Assert.That(method, Is.Not.Null, "BackdropShadow に public static Apply(IEnumerable<Renderer>, bool) が無い");
            Invoke(method, null, receivers, shown);
        }

        /// <summary>BackdropShadow.Shown（public static bool）を読む。</summary>
        private static bool Shown()
        {
            var property = BackdropType().GetProperty("Shown", BindingFlags.Public | BindingFlags.Static);
            Assert.That(property, Is.Not.Null, "BackdropShadow に public static Shown が無い");
            Assert.That(property.PropertyType, Is.EqualTo(typeof(bool)), "Shown の型が bool ではない");
            Assert.That(property.GetGetMethod(), Is.Not.Null, "Shown に public の get が無い");
            try
            {
                return (bool)property.GetValue(null);
            }
            catch (TargetInvocationException e)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        /// <summary>BackdropShadow.Toggle()（public static void）。無ければテストを失敗させる。</summary>
        private static MethodInfo ToggleMethod()
        {
            var method = BackdropType().GetMethod("Toggle", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "BackdropShadow に public static Toggle() が無い");
            return method;
        }

        /// <summary>BackdropShadow を新しい GameObject に付ける。EditMode なので Unity のメッセージは呼ばれない。</summary>
        private Component NewBackdropShadow()
        {
            var type = BackdropType();
            var component = NewObject("VRMate (test)").AddComponent(type);
            Assert.That(component, Is.Not.Null, "ハーネス: BackdropShadow を付けられない");
            return component;
        }

        /// <summary>component の Unity のメッセージ name（引数なし、public でも private でもよい）を呼ぶ。IEnumerator を返すなら最後まで進める。</summary>
        private static void SendMessage(Component component, string name)
        {
            var method = component.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, component.GetType().Name + " に " + name + "() が無い");
            var result = Invoke(method, component);
            var steps = result as IEnumerator;
            while (steps != null && steps.MoveNext())
            {
            }
        }

        /// <summary>method を呼ぶ。中で投げた例外は、反射の包みを外してそのまま投げ直す。</summary>
        private static object Invoke(MethodInfo method, object target, params object[] arguments)
        {
            try
            {
                return method.Invoke(target, arguments.Length == 0 ? null : arguments);
            }
            catch (TargetInvocationException e)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        // ---- ハーネス: SaveLoadHandler ----

        private static Type HandlerType()
        {
            var type = Type.GetType("SaveLoadHandler, Assembly-CSharp");
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に SaveLoadHandler が無い");
            return type;
        }

        private static Type SettingsType()
        {
            var type = HandlerType().GetNestedType("SettingsData", BindingFlags.Public);
            Assert.That(type, Is.Not.Null, "SaveLoadHandler に public の SettingsData が無い");
            return type;
        }

        private static FieldInfo BackdropShadowField()
        {
            var field = SettingsType().GetField("backdropShadow", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(field, Is.Not.Null, "SettingsData に public の backdropShadow が無い");
            Assert.That(field.FieldType, Is.EqualTo(typeof(bool)), "SettingsData.backdropShadow の型が bool ではない");
            return field;
        }

        private static PropertyInfo InstanceProperty()
        {
            var property = HandlerType().GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            Assert.That(property, Is.Not.Null, "ハーネス: SaveLoadHandler.Instance が無い");
            Assert.That(property.GetSetMethod(true), Is.Not.Null, "ハーネス: SaveLoadHandler.Instance に set が無い");
            return property;
        }

        private static void SetInstance(object handler)
        {
            InstanceProperty().GetSetMethod(true).Invoke(null, new[] { handler });
            Assert.That(InstanceProperty().GetValue(null), Is.SameAs(handler), "ハーネス: SaveLoadHandler.Instance を書けていない");
        }

        private static FieldInfo DataField()
        {
            var field = HandlerType().GetField("data", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(field, Is.Not.Null, "ハーネス: SaveLoadHandler に public の data が無い");
            return field;
        }

        private static FieldInfo HandlerStaticField(string name)
        {
            var field = HandlerType().GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "ハーネス: SaveLoadHandler に private static の " + name + " が無い");
            Assert.That(field.FieldType, Is.EqualTo(typeof(string)), "ハーネス: SaveLoadHandler." + name + " が string ではない");
            return field;
        }

        /// <summary>
        /// 設定値 backdropShadow を持つ SaveLoadHandler を作り、SaveLoadHandler.Instance にする。
        /// Awake は実際の settings.json を読み書きするので、EditMode で Awake が走らない（ExecuteAlways・ExecuteInEditMode が無い）ことを先に確かめる。
        /// </summary>
        private Component NewSaveLoadHandler(bool backdropShadow)
        {
            var type = HandlerType();
            AssertDoesNotRunInEditMode(type);
            var handler = NewObject("SaveLoadHandler (test)").AddComponent(type);
            Assert.That(handler, Is.Not.Null, "ハーネス: SaveLoadHandler を付けられない");
            DataField().SetValue(handler, Activator.CreateInstance(SettingsType()));
            SetBackdropShadow(handler, backdropShadow);
            SetInstance(handler);
            return handler;
        }

        private static void SetBackdropShadow(Component handler, bool value)
        {
            BackdropShadowField().SetValue(DataField().GetValue(handler), value);
            Assert.That(BackdropShadowSetting(handler), Is.EqualTo(value), "ハーネス: backdropShadow を書けていない");
        }

        private static bool BackdropShadowSetting(Component handler)
        {
            return (bool)BackdropShadowField().GetValue(DataField().GetValue(handler));
        }

        private static string FilePath(Component handler)
        {
            var property = HandlerType().GetProperty("FilePath", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(property, Is.Not.Null, "ハーネス: SaveLoadHandler に private の FilePath が無い");
            return (string)property.GetValue(handler);
        }

        /// <summary>
        /// SaveLoadHandler の保存先を、新しい一時フォルダの settings.json に差し替えてそのパスを返す。
        /// 差し替えた後の保存先が一時フォルダのファイルでなければ、何も保存しないうちにテストを止める。実際の settings.json の様子は TearDown で比べる。
        /// </summary>
        private string RedirectSettingsFile(Component handler)
        {
            var fileName = HandlerStaticField("fileName");
            var dataDir = HandlerStaticField("customDataDir");
            _realSettingsPath = Path.GetFullPath(FilePath(handler));
            _realSettingsBefore = Describe(_realSettingsPath);
            _savedFileName = fileName.GetValue(null);
            _savedDataDir = dataDir.GetValue(null);
            _redirected = true;

            var temp = Path.GetFullPath(Path.GetTempPath());
            _folder = Path.Combine(temp, FolderPrefix + Guid.NewGuid().ToString("N"));
            var path = Path.Combine(_folder, "settings.json");
            fileName.SetValue(null, path);

            var resolved = Path.GetFullPath(FilePath(handler));
            if (!string.Equals(resolved, path, StringComparison.OrdinalIgnoreCase) || string.Equals(resolved, _realSettingsPath, StringComparison.OrdinalIgnoreCase))
            {
                Assert.Fail("ハーネス: 保存先を一時フォルダに差し替えられていない（保存する前に止める）: " + resolved);
            }

            Assert.That(File.Exists(path), Is.False, "ハーネス: 差し替えた保存先にもうファイルがある");
            return path;
        }

        /// <summary>保存されたファイルの backdropShadow（"True"・"False"）。ファイルが無い・項目が無い・真偽値でないときはその旨の文字列。</summary>
        private static string SavedBackdropShadow(string path)
        {
            if (!File.Exists(path))
            {
                return "（ファイルが無い）";
            }

            var token = JObject.Parse(File.ReadAllText(path))["backdropShadow"];
            if (token == null)
            {
                return "（backdropShadow が無い）";
            }

            return token.Type == JTokenType.Boolean ? token.Value<bool>().ToString() : "（真偽値でない: " + token + "）";
        }

        /// <summary>ファイルの有無・大きさ・更新時刻（中身は読まない）。</summary>
        private static string Describe(string path)
        {
            if (!File.Exists(path))
            {
                return "無い";
            }

            var info = new FileInfo(path);
            return "length=" + info.Length + " lastWriteUtc=" + info.LastWriteTimeUtc.Ticks;
        }

        private void DeleteFolder()
        {
            var folder = _folder;
            _folder = null;
            if (folder == null || !Directory.Exists(folder))
            {
                return;
            }

            // 自分で作ったフォルダ以外は消さない
            var temp = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var full = Path.GetFullPath(folder);
            if (!string.Equals(Path.GetDirectoryName(full), temp, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(full).StartsWith(FolderPrefix, StringComparison.Ordinal))
            {
                Assert.Fail("片付けるフォルダが一時フォルダの下でない: " + full);
            }

            Directory.Delete(full, true);
        }

        private static void AssertDoesNotRunInEditMode(Type type)
        {
            var runs = type.IsDefined(typeof(ExecuteAlways), true) || type.IsDefined(typeof(ExecuteInEditMode), true);
            Assert.That(runs, Is.False, "ハーネス: " + type.Name + " は EditMode でも Awake が走るので、テストで付けられない");
        }

        // ---- ハーネス: SystemTray ----

        private static Type TrayType()
        {
            var type = Type.GetType("SystemTray, Assembly-CSharp");
            Assert.That(type, Is.Not.Null, "Assembly-CSharp に SystemTray が無い");
            return type;
        }

        /// <summary>
        /// SystemTray を新しい GameObject に付けて、private の BuildMenu() を呼んだ結果（行の文字列と選んだときの処理）。
        /// Awake はトレイのアイコンを作るので、EditMode で Awake が走らないことを先に確かめる。
        /// </summary>
        private List<(string Label, Action Select)> Menu()
        {
            var type = TrayType();
            AssertDoesNotRunInEditMode(type);
            var tray = NewObject("SystemTray (test)").AddComponent(type);
            Assert.That(tray, Is.Not.Null, "ハーネス: SystemTray を付けられない");
            var method = type.GetMethod("BuildMenu", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            Assert.That(method, Is.Not.Null, "ハーネス: SystemTray に BuildMenu() が無い");

            var rows = (IEnumerable)Invoke(method, tray);
            Assert.That(rows, Is.Not.Null, "ハーネス: BuildMenu() が null を返した");
            var menu = rows.Cast<object>().Select(row =>
            {
                var pair = (ValueTuple<string, Action>)row;
                return (Label: pair.Item1, Select: pair.Item2);
            }).ToList();
            Assert.That(menu.Select(row => row.Label), Has.Member(QuitRow), "ハーネス: メニューに Quit MateEngine の行が無い");
            return menu;
        }

        /// <summary>"Avatar Shadow" を含む行の位置。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static int ShadowRow(List<(string Label, Action Select)> menu)
        {
            var rows = Enumerable.Range(0, menu.Count).Where(i => menu[i].Label != null && menu[i].Label.Contains(RowName)).ToList();
            Assert.That(rows.Count, Is.EqualTo(1), "\"" + RowName + "\" を含む行の数。メニュー:\n  " + string.Join("\n  ", menu.Select(row => row.Label)));
            Assert.That(menu[rows[0]].Select, Is.Not.Null, "\"" + RowName + "\" の行に選んだときの処理が無い");
            return rows[0];
        }

        private static string ShadowLabel(List<(string Label, Action Select)> menu)
        {
            return menu[ShadowRow(menu)].Label;
        }

        private static int RowIndex(List<(string Label, Action Select)> menu, string label)
        {
            var index = menu.FindIndex(row => row.Label == label);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "ハーネス: メニューに " + label + " の行が無い");
            return index;
        }

        // ---- ハーネス: ソースの形 ----

        /// <summary>差し替え用の環境変数が指すファイルか、Assets からの相対パスのファイルの中身。</summary>
        private static string ReadSource(string overrideVariable, string relativePath)
        {
            var overridePath = Environment.GetEnvironmentVariable(overrideVariable);
            var path = string.IsNullOrEmpty(overridePath) ? Path.Combine(Application.dataPath, relativePath) : overridePath;
            var fileName = Path.GetFileName(relativePath);
            Assert.That(File.Exists(path), Is.True, fileName + " が見つからない: " + path);

            var source = File.ReadAllText(path);
            Assert.That(source, Is.Not.Empty, fileName + " が空: " + path);
            return source;
        }

        /// <summary>ReadSource の中身から、コメントと文字列・文字リテラルの中身を除いたもの。className のクラスが無ければテストを失敗させる。</summary>
        private static string ReadCode(string overrideVariable, string relativePath, string className)
        {
            var code = MaskCommentsAndLiterals(ReadSource(overrideVariable, relativePath), false);
            Assert.That(Regex.IsMatch(code, @"(?<![\w.])class\s+" + className + @"\b"), Is.True, Path.GetFileName(relativePath) + " に " + className + " クラスが無い");
            return code;
        }

        /// <summary>
        /// コメントを空白に置き換え、keepLiterals でなければ文字列・文字リテラルの中身も _ に置き換える。長さと改行の位置は変えない。
        /// </summary>
        private static string MaskCommentsAndLiterals(string source, bool keepLiterals)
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
                            result.Append(keepLiterals ? "\"\"" : "__");
                            i += 2;
                            continue;
                        }

                        if (source[i] == '"')
                        {
                            result.Append('"');
                            i++;
                            break;
                        }

                        result.Append(keepLiterals || source[i] == '\n' || source[i] == '\r' ? source[i] : '_');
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
                            result.Append(keepLiterals ? source.Substring(i, 2) : "__");
                            i += 2;
                            continue;
                        }

                        result.Append(keepLiterals ? source[i] : '_');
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

        /// <summary>ソースの一部（クラスの本文）と、ソースの先頭からの位置。</summary>
        private sealed class Span
        {
            public Span(string text, int offset)
            {
                Text = text;
                Offset = offset;
            }

            public string Text { get; }

            public int Offset { get; }
        }

        /// <summary>class name の本文（{ と } の内側）。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static Span ClassBody(string code, string name)
        {
            var matches = new Regex(@"(?<![\w.])class\s+" + name + @"\b[^{;]*\{").Matches(code);
            Assert.That(matches.Count, Is.EqualTo(1), "class " + name + " の宣言がちょうど 1 つ見つからない");
            var open = matches[0].Index + matches[0].Length - 1;
            var close = Matching(code, open);
            return new Span(code.Substring(open + 1, close - open - 1), open + 1);
        }

        /// <summary>scope の直下にある、引数の無いメソッド name の本文（{ } の内側）の、scope の中での位置と長さ。ちょうど 1 つでなければテストを失敗させる。</summary>
        private static (int Start, int Length) FindMethodRange(Span scope, string name)
        {
            var declarations = new Regex(@"(?<![\w.])@?" + name + @"\s*\(\s*\)\s*\{").Matches(scope.Text).Cast<Match>()
                .Where(m => Depth(scope.Text, m.Index) == 0)
                .ToList();
            Assert.That(declarations.Count, Is.EqualTo(1), name + "() の宣言（{ } の本文）がちょうど 1 つ見つからない");

            var open = declarations[0].Index + declarations[0].Length - 1;
            var close = Matching(scope.Text, open);
            return (open + 1, close - open - 1);
        }

        private static string FindMethodBody(Span scope, string name)
        {
            var range = FindMethodRange(scope, name);
            return scope.Text.Substring(range.Start, range.Length);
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
