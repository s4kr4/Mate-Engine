using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using NUnit.Framework;

namespace VRMate.Tests
{
    /// <summary>
    /// 分けた引数の列を、Windows のコマンドライン 1 本に戻すこと。
    /// 戻した文字列の前に "x " を付けて CommandLineToArgvW（shell32.dll）で分け直すと、2 番目以降が元の列と個数・順番・中身まで一致する。
    /// 先頭の "x" はプログラム名の代わりで、プログラム名は別の規則で解析されるため、引数の解析と分けるために置く。
    /// 中身は NUL を除く任意の文字列（空文字・空白・タブ・引用符・バックスラッシュの連続・改行・非 ASCII・cmd のメタ文字を含む）。
    /// 引数が 0 個なら空文字を返す。列が null なら ArgumentNullException、要素に null があれば ArgumentException を出す。
    /// 戻した文字列の形（どこに引用符を付けるか）は決めず、分け直した結果だけで確かめる。
    /// </summary>
    public class CommandLineTextTests
    {
        private static string Chars(params int[] codes)
        {
            return new string(codes.Select(code => (char)code).ToArray());
        }

        /// <summary>1 つの引数として試す中身。ラベルは日本語で、中身そのものはラベルに入れない。</summary>
        private static IEnumerable<KeyValuePair<string, string>> Values()
        {
            yield return Value("英字だけ", "a");
            yield return Value("空文字", "");

            // 空白・タブ
            yield return Value("途中に空白", "a b");
            yield return Value("先頭に空白", " a");
            yield return Value("末尾に空白", "a ");
            yield return Value("空白 1 つだけ", " ");
            yield return Value("タブだけ", Chars(0x09));
            yield return Value("途中にタブ", "a" + Chars(0x09) + "b");

            // 引用符
            yield return Value("引用符 1 つだけ", "\"");
            yield return Value("途中に引用符", "a\"b");
            yield return Value("引用符 2 つだけ", "\"\"");
            yield return Value("末尾に引用符", "a\"");
            yield return Value("先頭に引用符", "\"a");
            yield return Value("引用符で囲んだ空白入り", "\"a b\"");

            // バックスラッシュの連続
            yield return Value("途中にバックスラッシュ 1 つ", @"a\b");
            yield return Value("途中にバックスラッシュ 2 つ", @"a\\b");
            yield return Value("末尾にバックスラッシュ 1 つ", @"a\");
            yield return Value("末尾にバックスラッシュ 2 つ", @"a\\");
            yield return Value("バックスラッシュ 1 つだけ", @"\");
            yield return Value("バックスラッシュ 2 つだけ", @"\\");
            yield return Value("引用符の直前にバックスラッシュ 1 つ", @"a\""b");
            yield return Value("引用符の直前にバックスラッシュ 2 つ", @"a\\""b");
            yield return Value("末尾がバックスラッシュと引用符", @"a\""");
            yield return Value("空白入りで末尾にバックスラッシュ 1 つ", @"C:\Program Files\");
            yield return Value("空白入りで末尾にバックスラッシュ 2 つ", @"a b\\");
            yield return Value("引用符とバックスラッシュが交互で末尾にバックスラッシュ", @"\""\\""a b\");

            // パスと実際の引数の形
            yield return Value("Windows のパス", @"C:\Users\x\settings_instance2.json");
            yield return Value("UNC パス", @"\\server\share");
            yield return Value("オプション名", "--instance");
            yield return Value("数字", "2");
            yield return Value("ファイル名", "settings_instance2.json");

            // 非 ASCII
            yield return Value("日本語と空白", "設定 ファイル.json");
            yield return Value("サロゲートペア", Chars(0xD83D, 0xDE00));
            yield return Value("空白とサロゲートペアと末尾のバックスラッシュ", "顔 " + Chars(0xD83D, 0xDE00) + @"\");
            yield return Value("全角の空白とノーブレークスペース", Chars(0x3000) + "a" + Chars(0xA0));

            // 改行・制御文字
            yield return Value("途中に LF", "a" + Chars(0x0A) + "b");
            yield return Value("途中に CRLF", "a" + Chars(0x0D, 0x0A) + "b");
            yield return Value("LF だけ", Chars(0x0A));
            yield return Value("NUL 以外の制御文字", Chars(0x01, 0x0B, 0x0C, 0x1F));

            // cmd のメタ文字
            yield return Value("空白で区切った cmd のメタ文字", "& | ^ % < > !");
            yield return Value("空白なしの cmd のメタ文字", "a&b|c^d<e>f!g");
            yield return Value("環境変数の形", "%PATH%");
        }

        private static KeyValuePair<string, string> Value(string label, string value)
        {
            return new KeyValuePair<string, string>(label, value);
        }

        private static TestCaseData Case(string testName, string label, string[] args)
        {
            return new TestCaseData(new object[] { args }).SetName(testName + "(" + label + ")");
        }

        private static IEnumerable<TestCaseData> Alone()
        {
            foreach (var v in Values())
            {
                yield return Case("Join_RoundTripsThroughCommandLineToArgvW_ForASingleArgument", v.Key, new[] { v.Value });
            }
        }

        private static IEnumerable<TestCaseData> BetweenOthers()
        {
            foreach (var v in Values())
            {
                yield return Case("Join_RoundTripsThroughCommandLineToArgvW_ForAnArgumentBetweenOthers", v.Key, new[] { "前", v.Value, "後" });
            }
        }

        private static IEnumerable<TestCaseData> TwiceInARow()
        {
            foreach (var v in Values())
            {
                yield return Case("Join_RoundTripsThroughCommandLineToArgvW_ForTheSameArgumentTwiceInARow", v.Key, new[] { v.Value, v.Value });
            }
        }

        private static IEnumerable<TestCaseData> Lists()
        {
            const string name = "Join_RoundTripsThroughCommandLineToArgvW_ForArgumentLists";
            yield return Case(name, "0 個", new string[0]);
            yield return Case(name, "2 番目のインスタンスの起動引数", new[] { "--instance", "2", "--savefile", "settings_instance2.json" });
            yield return Case(name, "空白入りのパスを含む起動引数", new[] { "--savefile", @"C:\Users\x y\設定 ファイル.json", "--instance", "2" });
            yield return Case(name, "空文字が 3 つ", new[] { "", "", "" });
            yield return Case(name, "空文字が先頭", new[] { "", "a" });
            yield return Case(name, "空文字が末尾", new[] { "a", "" });
            yield return Case(name, "末尾がバックスラッシュの引数の後に引数", new[] { @"C:\Program Files\", "b", @"a\\", @"c d" });
            yield return Case(
                name,
                "6 個の混在",
                new[] { "--flag", @"a\""b c", "", @"C:\dir with space\", "x" + Chars(0x0A) + "y", "& | ^ % < > !" });
        }

        // ---- 往復 ----

        /// <summary>引数 1 個を戻した文字列を CommandLineToArgvW で分け直すと、元の 1 個と一致する。</summary>
        [TestCaseSource(nameof(Alone))]
        public void Join_RoundTripsThroughCommandLineToArgvW_ForASingleArgument(string[] args)
        {
            AssertRoundTrips(args);
        }

        /// <summary>前後に普通の引数がある真ん中の引数も、前後の引数とくっつかず、そのままの中身で分け直される。</summary>
        [TestCaseSource(nameof(BetweenOthers))]
        public void Join_RoundTripsThroughCommandLineToArgvW_ForAnArgumentBetweenOthers(string[] args)
        {
            AssertRoundTrips(args);
        }

        /// <summary>同じ引数を 2 つ続けても、2 つの引数として分け直される（くっついたり消えたりしない）。</summary>
        [TestCaseSource(nameof(TwiceInARow))]
        public void Join_RoundTripsThroughCommandLineToArgvW_ForTheSameArgumentTwiceInARow(string[] args)
        {
            AssertRoundTrips(args);
        }

        /// <summary>0 個・実際の起動引数・空文字の並び・混在した 6 個の列も、個数・順番・中身がすべて一致して分け直される。</summary>
        [TestCaseSource(nameof(Lists))]
        public void Join_RoundTripsThroughCommandLineToArgvW_ForArgumentLists(string[] args)
        {
            AssertRoundTrips(args);
        }

        // ---- 0 個 ----

        /// <summary>引数が 0 個なら空文字を返す。</summary>
        [Test]
        public void Join_ReturnsEmptyString_WhenThereAreNoArguments()
        {
            Assert.That(CommandLineText.Join(new string[0]), Is.EqualTo(string.Empty), "配列");
            Assert.That(CommandLineText.Join(new List<string>()), Is.EqualTo(string.Empty), "List");
        }

        // ---- null ----

        /// <summary>列が null なら ArgumentNullException を出す。</summary>
        [Test]
        public void Join_ThrowsArgumentNullException_WhenArgsIsNull()
        {
            Assert.Throws<ArgumentNullException>(() => CommandLineText.Join(null));
        }

        private static IEnumerable<TestCaseData> ListsWithNull()
        {
            const string name = "Join_ThrowsArgumentException_WhenAnElementIsNull";
            yield return Case(name, "null だけ", new string[] { null });
            yield return Case(name, "null が先頭", new[] { null, "a", "b" });
            yield return Case(name, "null が途中", new[] { "a", null, "b" });
            yield return Case(name, "null が末尾", new[] { "a", "b", null });
            yield return Case(name, "空文字の後に null", new[] { "", null });
        }

        /// <summary>要素に null が 1 つでもあれば ArgumentException（ArgumentNullException を含む）を出す。</summary>
        [TestCaseSource(nameof(ListsWithNull))]
        public void Join_ThrowsArgumentException_WhenAnElementIsNull(string[] args)
        {
            Assert.That(() => CommandLineText.Join(args), Throws.InstanceOf<ArgumentException>());
        }

        // ---- 分け直しの道具（shell32.dll の CommandLineToArgvW） ----

        /// <summary>分け直しの道具が、手で書いたコマンドラインを Windows の規則どおりに分ける。</summary>
        [Test]
        public void Splitter_SplitsHandWrittenCommandLines_ByTheWindowsRules()
        {
            RequireSplitter();

            Assert.That(Split(@"x a ""b c"" d\""e"), Is.EqualTo(new[] { "x", "a", "b c", @"d""e" }));
            Assert.That(Split(@"x a\b ""c\\"" ""d\\\""e"" """""), Is.EqualTo(new[] { "x", @"a\b", @"c\", @"d\""e", "" }));
            Assert.That(Split("x"), Is.EqualTo(new[] { "x" }));
            Assert.That(Split("x "), Is.EqualTo(new[] { "x" }));
        }

        private static void AssertRoundTrips(string[] args)
        {
            RequireSplitter();

            var joined = CommandLineText.Join(args);
            Assert.That(joined, Is.Not.Null, "Join が null を返した（元の列 " + Show(args) + "）");

            var split = Split("x " + joined);
            var where = "元の列 " + Show(args) + " / 戻した文字列 " + Show(joined) + " / 分け直した列 " + Show(split);

            Assert.That(split.Length, Is.GreaterThanOrEqualTo(1), where + ": 何も分けられなかった");
            Assert.That(split[0], Is.EqualTo("x"), where + ": 先頭のプログラム名が崩れた");
            var rest = split.Skip(1).ToArray();
            Assert.That(rest.Length, Is.EqualTo(args.Length), where + ": 個数");
            for (var i = 0; i < args.Length; i++)
            {
                Assert.That(rest[i], Is.EqualTo(args[i]), where + ": " + i + " 番目");
            }
        }

        /// <summary>CommandLineToArgvW を呼べない環境（Windows でない）では、この確かめを SKIP にする。</summary>
        private static void RequireSplitter()
        {
            string[] probe;
            try
            {
                probe = Split("x a");
            }
            catch (DllNotFoundException e)
            {
                Assert.Ignore("CommandLineToArgvW を呼べない環境のため確かめられない: " + e.Message);
                return;
            }
            catch (EntryPointNotFoundException e)
            {
                Assert.Ignore("CommandLineToArgvW を呼べない環境のため確かめられない: " + e.Message);
                return;
            }

            Assert.That(probe, Is.EqualTo(new[] { "x", "a" }), "分け直しの道具が \"x a\" を分けられない");
        }

        [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CommandLineToArgvW(string lpCmdLine, out int pNumArgs);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        private static string[] Split(string commandLine)
        {
            int count;
            var argv = CommandLineToArgvW(commandLine, out count);
            if (argv == IntPtr.Zero)
            {
                Assert.Fail("CommandLineToArgvW が失敗した（Win32 エラー " + Marshal.GetLastWin32Error() + "）: " + Show(commandLine));
            }

            try
            {
                var result = new string[count];
                for (var i = 0; i < count; i++)
                {
                    result[i] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                }

                return result;
            }
            finally
            {
                LocalFree(argv);
            }
        }

        private static string Show(string text)
        {
            if (text == null)
            {
                return "null";
            }

            var sb = new StringBuilder("\"");
            foreach (var c in text)
            {
                if (c == '\\' || c == '"')
                {
                    sb.Append('\\').Append(c);
                }
                else if (c < 0x20 || c > 0x7E)
                {
                    sb.Append("\\u").Append(((int)c).ToString("X4"));
                }
                else
                {
                    sb.Append(c);
                }
            }

            return sb.Append('"').ToString();
        }

        private static string Show(string[] list)
        {
            return "[" + string.Join(", ", list.Select(item => Show(item)).ToArray()) + "]";
        }
    }
}
