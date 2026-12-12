using Avalonia.Headless;
using Avalonia.Input;

internal static class LineEndEditingChecks
{
    public static void Run(Action<bool, string> check)
    {
        using var session = new EditorSession();
        foreach (var (text, start, keys, expected) in new[]
        {
            ("abcd", 2, "d$", "ab"),
            ("abc\r\ndef", 1, "d$", "a\r\ndef"),
            ("前👩‍💻後", 6, "d$", "前👩‍💻"),
            ("abc\ndef\nghi", 1, "d2$", "a\nghi"),
            ("abc", 0, "d$", "")
        })
        {
            session.Reset(text, start); session.Keys(keys);
            check(session.Editor.Text == expected && session.Rich.Caret == start,
                keys + "は行末まで削除し、削除開始位置（残った文字の後ろ）を維持");
        }
        session.Reset("abcd", 2); session.Keys("d$"); session.Keys("h");
        check(session.Rich.Caret == 1, "d$の直後のhは1文字だけ戻る");
        foreach (var keys in new[] { "D", "vD" })
        {
            session.Reset("abcd\nnext", 2);
            session.Keys(keys);
            check(session.Editor.Text == "ab\nnext" && session.Rich.Caret == 2,
                keys + "は行末までを削除し、改行と削除開始位置を維持する");
        }
        session.Reset("abc", 2);
        session.Keys("x");
        check(session.Editor.Text == "ab" && session.Rich.Caret == 2, "末尾のxは削除開始位置を維持する");
        var register = typeof(ViMarkdown.MainWindow).GetField("_register",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var before = register.GetValue(session.Window);
        session.Reset("abc");
        session.Keys("$2");
        check(session.Rich.Caret == 3, "回数を入力中も行末直後の位置を保つ");
        session.Keys("x");
        check(session.Editor.Text == "abc" && Equals(register.GetValue(session.Window), before),
            "行末直後の2xは本文と削除レジスタを変更しない");
        session.Reset("abcd", 2); session.Keys("c$"); session.Window.KeyTextInput("X");
        check(session.Editor.Text == "abX", "c$は削除位置から挿入");
        session.Key(PhysicalKey.Escape);
        session.Reset("abcd", 2); session.Keys("d0");
        check(session.Editor.Text == "cd" && session.Rich.Caret == 0, "d0の削除範囲と位置を維持");
        session.Reset("abcd", 2); session.Keys("c0"); session.Window.KeyTextInput("X");
        check(session.Editor.Text == "Xcd", "c0の変更範囲と挿入位置を維持");
    }
}
