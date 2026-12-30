using Microsoft.VisualStudio.TestTools.UnitTesting;
namespace PowerAccent.Core;

public partial class PowerAccent
{
    private enum LetterKey { Sample }
    private static class WindowsFunctions { public static bool IsShiftState() => false; }
    private sealed class Preferences { public bool ShowUnicodeDescription { get; set; } }
    private readonly Preferences _settingService = new();
    private bool _initialShiftState;
    private bool _showUnicodeDescription;
    private string[] _characters, _characterDescriptions;
    private static string[] GetCharacters(LetterKey key) => ["A", "a\u0301", "\U0001f30e"];
    private static class UnicodeHelper
    {
        public static int Requests;
        public static string GetCharacterName(string text)
        {
            ++Requests;
            return text switch {
                "A" => "LATIN CAPITAL LETTER A",
                "a" => "small",
                "\u0301" => "mark",
                "\U0001f30e" => "earth",
                _ => throw new ArgumentOutOfRangeException(nameof(text))
            };
        }
    }

    public void Check(bool visible)
    {
        _settingService.ShowUnicodeDescription = visible;
        UnicodeHelper.Requests = 0;
        PrepareCharacters(LetterKey.Sample);
        Assert.AreEqual(visible, _showUnicodeDescription);
        CollectionAssert.AreEqual(GetCharacters(LetterKey.Sample), _characters);
        Assert.AreEqual(visible ? 4 : 0, UnicodeHelper.Requests);
        Assert.AreEqual(visible ? 3 : 0, _characterDescriptions.Length);
        if (visible)
        {
            Assert.AreEqual("(U+0041) LATIN CAPITAL LETTER A", _characterDescriptions[0]);
            StringAssert.Contains(_characterDescriptions[1], "small, mark");
            StringAssert.Contains(_characterDescriptions[2], "1F30E");
        }
    }
}

[TestClass, DoNotParallelize]
public sealed class Selection
{
    [TestMethod] public void Hidden() => new PowerAccent().Check(false);
    [TestMethod] public void Visible() => new PowerAccent().Check(true);
    [TestMethod] public void EnabledThenDisabled()
    {
        var app = new PowerAccent();
        app.Check(true);
        app.Check(false);
    }
}
