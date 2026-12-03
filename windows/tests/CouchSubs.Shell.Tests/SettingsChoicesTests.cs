// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.Shell.Tests;

/// <summary>
/// Sadeleştirilmiş Ayarlar'ın seçimleri: eski alanlardan okunur, onlara yazılır; "Özel" okumak değer değiştirmez; eski
/// ayar dosyası yüklenip kaydedilince alanlar aynı kalır. Ortak deneme dosyası
/// core/Tests/CouchSubsCoreTests/Fixtures/settings-choices.json (Mac/iPhone SettingsChoicesTests.swift ve Android
/// SettingsChoicesTest.kt aynı dosyayı okur). "Yerinde çiz" (drawScreenInPlace) yalnız Mac'te; o vakalar atlanır.
/// </summary>
public class SettingsChoicesTests
{
    private static JsonElement Fixture([CallerFilePath] string source = "") => JsonDocument.Parse(File.ReadAllText(
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(source)!, "..", "..", "..", "core", "Tests", "CouchSubsCoreTests", "Fixtures",
            "settings-choices.json"))).RootElement;

    private static readonly string[] Groups = ["screenText", "buttonPrompts", "gamePhone", "gamePacks", "pace", "nameColor", "previousLines"];

    private static NameColorMode Mode(string name) => name switch
    {
        "text" => NameColorMode.Text,
        "single" => NameColorMode.Single,
        "line" => NameColorMode.Line,
        _ => NameColorMode.Speaker,
    };

    private static string Name(NameColorMode mode) => mode.ToString().ToLowerInvariant();

    private static UserSettings Set(UserSettings s, string name, JsonElement v) => name switch
    {
        "autoScreenText" => s with { AutoScreenText = v.GetBoolean() },
        "gameAreaPresets" => s with { GameAreaPresets = v.GetBoolean() },
        "screenTextPhone" => s with { ScreenTextPhone = v.GetBoolean() },
        "screenTextMission" => s with { ScreenTextMission = v.GetBoolean() },
        "screenTextHelp" => s with { ScreenTextHelp = v.GetBoolean() },
        "screenTextMenus" => s with { ScreenTextMenus = v.GetBoolean() },
        "screenTextOther" => s with { ScreenTextOther = v.GetBoolean() },
        "autoReadGamePhone" => s with { AutoReadGamePhone = v.GetBoolean() },
        "phoneMessagesPanel" => s with { PhoneMessagesPanel = v.GetBoolean() },
        "gamePacks" => s with { GamePacks = v.GetBoolean() },
        "packOnlySubtitles" => s with { PackOnlySubtitles = v.GetBoolean() },
        "misreadWaitMs" => s with { MisreadWaitMs = v.GetInt32() },
        "partialWaitMs" => s with { PartialWaitMs = v.GetInt32() },
        "speakerColors" => s with { SpeakerColors = v.GetBoolean() },
        "nameColorMode" => s with { Style = s.Style with { NameColorMode = Mode(v.GetString()!) } },
        "fastSubtitleDetection" => s with { FastSubtitleDetection = v.GetBoolean() },
        "setTextApart" => s with { SetTextApart = v.GetBoolean() },
        "screenTextBeside" => s with { ScreenTextBeside = v.GetBoolean() },
        // Önceki satırlar: Windows'ta görünüm alanları (Style.StackPrevious, Style.History, …).
        "stackPrevious" => s with { Style = s.Style with { StackPrevious = v.GetBoolean() } },
        "history" => s with { Style = s.Style with { History = v.GetBoolean() } },
        "historyLines" => s with { Style = s.Style with { HistoryLines = v.GetInt32() } },
        "historyFade" => s with { Style = s.Style with { HistoryFade = v.GetInt32() } },
        _ => throw new ArgumentException(name),
    };

    private static object Get(UserSettings s, string name) => name switch
    {
        "autoScreenText" => s.AutoScreenText,
        "gameAreaPresets" => s.GameAreaPresets,
        "screenTextPhone" => s.ScreenTextPhone,
        "screenTextMission" => s.ScreenTextMission,
        "screenTextHelp" => s.ScreenTextHelp,
        "screenTextMenus" => s.ScreenTextMenus,
        "screenTextOther" => s.ScreenTextOther,
        "autoReadGamePhone" => s.AutoReadGamePhone,
        "phoneMessagesPanel" => s.PhoneMessagesPanel,
        "gamePacks" => s.GamePacks,
        "packOnlySubtitles" => s.PackOnlySubtitles,
        "misreadWaitMs" => s.MisreadWaitMs,
        "partialWaitMs" => s.PartialWaitMs,
        "speakerColors" => s.SpeakerColors,
        "nameColorMode" => Name(s.Style.NameColorMode),
        "fastSubtitleDetection" => s.FastSubtitleDetection,
        "setTextApart" => s.SetTextApart,
        "screenTextBeside" => s.ScreenTextBeside,
        "stackPrevious" => s.Style.StackPrevious,
        "history" => s.Style.History,
        "historyLines" => s.Style.HistoryLines,
        "historyFade" => s.Style.HistoryFade,
        _ => throw new ArgumentException(name),
    };

    private static object Expected(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => v.GetInt32(),
        _ => v.GetString()!,
    };

    private static UserSettings From(JsonElement item, string key) =>
        item.TryGetProperty(key, out var fields)
            ? fields.EnumerateObject().Aggregate(new UserSettings(), (s, field) => Set(s, field.Name, field.Value))
            : new UserSettings();

    /// <summary>Yalnız Mac'te koşan vaka: yerinde çizim açık ya da drawScreenInPlace geçiyor.</summary>
    private static bool MacOnly(JsonElement item) =>
        (item.TryGetProperty("inPlaceAvailable", out var inPlace) && inPlace.GetBoolean()) || item.GetRawText().Contains("drawScreenInPlace");

    private static string Read(string group, UserSettings s) => group switch
    {
        "screenText" => s.ScreenTextChoiceOf() switch
        {
            ScreenTextChoice.Off => "off", ScreenTextChoice.MissionAndHelp => "missionAndHelp", ScreenTextChoice.All => "all", _ => "custom",
        },
        "buttonPrompts" => s.TranslatesButtonPrompts() ? "on" : "off",
        "gamePhone" => s.GamePhoneChoiceOf() switch { GamePhoneChoice.Off => "off", GamePhoneChoice.Panel => "panel", _ => "bubbles" },
        "gamePacks" => s.GamePacksChoiceOf() switch { GamePacksChoice.Off => "off", GamePacksChoice.PackOnly => "packOnly", _ => "on" },
        "pace" => s.TranslationPaceOf() switch
        {
            TranslationPace.Fast => "fast", TranslationPace.Balanced => "balanced", TranslationPace.Accurate => "accurate", _ => "custom",
        },
        "previousLines" => s.PreviousLinesChoiceOf() switch
        {
            PreviousLinesChoice.Off => "off", PreviousLinesChoice.History => "history", _ => "fast",
        },
        _ => Name(s.NameColorChoiceOf()),
    };

    private static UserSettings Write(string group, string choice, UserSettings s) => group switch
    {
        "screenText" => s.WithScreenTextChoice(choice switch
        {
            "off" => ScreenTextChoice.Off, "missionAndHelp" => ScreenTextChoice.MissionAndHelp, "all" => ScreenTextChoice.All, _ => ScreenTextChoice.Custom,
        }),
        "buttonPrompts" => s.WithButtonPrompts(choice == "on"),
        "gamePhone" => s.WithGamePhoneChoice(choice switch { "off" => GamePhoneChoice.Off, "panel" => GamePhoneChoice.Panel, _ => GamePhoneChoice.Bubbles }),
        "gamePacks" => s.WithGamePacksChoice(choice switch { "off" => GamePacksChoice.Off, "packOnly" => GamePacksChoice.PackOnly, _ => GamePacksChoice.On }),
        "pace" => s.WithTranslationPace(choice switch
        {
            "fast" => TranslationPace.Fast, "balanced" => TranslationPace.Balanced, "accurate" => TranslationPace.Accurate, _ => null,
        }),
        "previousLines" => s.WithPreviousLinesChoice(choice switch
        {
            "off" => PreviousLinesChoice.Off, "history" => PreviousLinesChoice.History, _ => PreviousLinesChoice.Fast,
        }),
        _ => s.WithNameColorChoice(Mode(choice)),
    };

    [Fact]
    public void ReadTable()
    {
        var count = 0;
        foreach (var group in Groups)
            foreach (var item in Fixture().GetProperty(group).GetProperty("read").EnumerateArray().Where(item => !MacOnly(item)))
            {
                var settings = From(item, "fields");
                var before = JsonSerializer.Serialize(settings);
                Assert.True(Read(group, settings) == item.GetProperty("choice").GetString(), $"{group}: {item.GetProperty("name")}");
                // Okumak (Özel dahil) hiçbir değeri değiştirmez.
                Assert.Equal(before, JsonSerializer.Serialize(settings));
                count++;
            }
        Assert.True(count > 20);
    }

    [Fact]
    public void WriteTable()
    {
        foreach (var group in Groups)
            foreach (var item in Fixture().GetProperty(group).GetProperty("write").EnumerateArray().Where(item => !MacOnly(item)))
            {
                var label = $"{group}: {item.GetProperty("name")}";
                var choice = item.GetProperty("choice").GetString()!;
                var settings = Write(group, choice, From(item, "from"));
                foreach (var field in item.GetProperty("expect").EnumerateObject())
                    Assert.True(Expected(field.Value).Equals(Get(settings, field.Name)), $"{label}: {field.Name}");
                if (choice != "custom") Assert.True(Read(group, settings) == choice, label + " (geri okuma)");
            }
    }

    [Fact]
    public void EverySelectableChoiceReadsBack()
    {
        foreach (var choice in SettingsChoices.SelectableScreenText)
            Assert.Equal(choice, new UserSettings().WithScreenTextChoice(choice).ScreenTextChoiceOf());
        foreach (var start in Enum.GetValues<GamePhoneChoice>())
            foreach (var choice in Enum.GetValues<GamePhoneChoice>())
                Assert.Equal(choice, new UserSettings().WithGamePhoneChoice(start).WithGamePhoneChoice(choice).GamePhoneChoiceOf());
        foreach (var choice in Enum.GetValues<GamePacksChoice>())
            Assert.Equal(choice, new UserSettings().WithGamePacksChoice(choice).GamePacksChoiceOf());
        foreach (var pace in Enum.GetValues<TranslationPace>())
            Assert.Equal(pace, new UserSettings().WithTranslationPace(pace).TranslationPaceOf());
        foreach (var mode in Enum.GetValues<NameColorMode>())
            Assert.Equal(mode, new UserSettings().WithNameColorChoice(mode).NameColorChoiceOf());
        foreach (var start in Enum.GetValues<PreviousLinesChoice>())
            foreach (var choice in Enum.GetValues<PreviousLinesChoice>())
                Assert.Equal(choice, new UserSettings().WithPreviousLinesChoice(start).WithPreviousLinesChoice(choice).PreviousLinesChoiceOf());
    }

    [Fact]
    public void Sections()
    {
        var fixture = Fixture();
        var sections = fixture.GetProperty("sections").EnumerateObject().ToList();
        foreach (var section in sections)
        {
            Assert.Equal(section.Value.GetString(), SettingsChoices.GroupOfLegacySection(section.Name)?.ToString().ToLowerInvariant());
            Assert.Equal(section.Value.GetString(), SettingsChoices.GroupOfLegacySection(section.Name.ToUpperInvariant())?.ToString().ToLowerInvariant());
        }
        Assert.Equal(sections.Count, SettingsChoices.LegacySections.Count);
        Assert.Equal(fixture.GetProperty("mainSections").EnumerateArray().Select(item => item.GetString()),
                     SettingsChoices.MainGroups.Select(group => group.ToString().ToLowerInvariant()));
        Assert.Null(SettingsChoices.GroupOfLegacySection("nothing"));
        // Windows'un eski NavItem sırası (Tag 0–8) Mac bölümleriyle aynı sırada.
        Assert.Equal(SettingsGroup.Translation, SettingsChoices.GroupOfLegacyPage(0));
        Assert.Equal(SettingsGroup.Reading, SettingsChoices.GroupOfLegacyPage(7));
        Assert.Equal(SettingsGroup.Devices, SettingsChoices.GroupOfLegacyPage(8));
        Assert.Null(SettingsChoices.GroupOfLegacyPage(9));
    }

    [Fact]
    public void RestoringAdvancedDefaults()
    {
        var table = Fixture().GetProperty("advancedDefaults");
        var restored = From(table, "from").RestoringAdvancedDefaults();
        foreach (var field in table.GetProperty("expect").EnumerateObject())
            Assert.True(Expected(field.Value).Equals(Get(restored, field.Name)), field.Name);
    }

    [Fact]
    public void LayoutNoticeIsMissingInOldFilesAndKeptWhenSaved()
    {
        Assert.False(JsonSerializer.Deserialize<UserSettings>("""{"AutoScreenText": true}""")!.SettingsLayoutNoticeSeen);
        var saved = JsonSerializer.Serialize(new UserSettings { SettingsLayoutNoticeSeen = true });
        Assert.True(JsonSerializer.Deserialize<UserSettings>(saved)!.SettingsLayoutNoticeSeen);
    }

    /// <summary>
    /// Eski sürümün ayar dosyası yüklenir, bütün seçimler okunur, kaydedilir: eski dosyadaki her alan baytı baytına aynı
    /// kalır (eski sürüme dönüş güvenli). Hesaplanan seçimler dosyaya yazılmaz.
    /// </summary>
    [Fact]
    public void LegacyFileRoundTripsUnchanged()
    {
        var table = Fixture().GetProperty("legacyFile");
        var old = new JsonObject();
        // Görünüm alanları (ad rengi, önceki satırlar) Windows'ta Style içindedir.
        var style = new SubtitleStyle();
        foreach (var field in table.GetProperty("fields").EnumerateObject())
        {
            var key = char.ToUpperInvariant(field.Name[0]) + field.Name[1..];
            if (field.Name == "nameColorMode")
                style = style with { NameColorMode = Mode(field.Value.GetString()!) };
            else if (field.Name == "stackPrevious")
                style = style with { StackPrevious = field.Value.GetBoolean() };
            else
                old[key] = JsonNode.Parse(field.Value.GetRawText());
        }
        old["Style"] = JsonNode.Parse(JsonSerializer.Serialize(style));
        var settings = JsonSerializer.Deserialize<UserSettings>(old.ToJsonString())!;
        foreach (var choice in table.GetProperty("choices").EnumerateObject())
            Assert.True(Read(choice.Name, settings) == choice.Value.GetString(), choice.Name);
        var saved = JsonNode.Parse(JsonSerializer.Serialize(settings))!.AsObject();
        foreach (var (key, value) in old)
            Assert.Equal(value!.ToJsonString(), saved[key]?.ToJsonString());
        foreach (var computed in new[] { "ScreenTextChoice", "GamePhoneChoice", "GamePacksChoice", "TranslationPace", "NameColorChoice", "PreviousLinesChoice" })
            Assert.False(saved.ContainsKey(computed), computed);
    }
}
