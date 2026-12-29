using SystemLens.Core.Search;

namespace SystemLens.Core.Tests;

public class SearchIndexTests
{
    private static SearchIndex<string> Index(params (string Title, string Words, string About)[] entries)
    {
        var index = new SearchIndex<string>();
        foreach ((string title, string words, string about) in entries)
        {
            index.Add(title, title, words, about);
        }

        return index;
    }

    private static string[] Found(SearchIndex<string> index, string query) => [.. index.Find(query)];

    private static readonly SearchIndex<string> Pages = Index(
        ("Storage", "disk space full", ""),
        ("Duplicate files", "copies same twice", ""),
        ("Connection", "internet wifi router slow", ""),
        ("Notifications from apps", "banner", ""),
        ("Memory use", "ram", "Memory holds what your apps are working with. Windows keeps files from the disk in it."),
        ("Café Player", "", ""));

    [Theory]
    [InlineData("storage", "Storage")]
    [InlineData("STOR", "Storage")] // The beginning is enough.
    [InlineData("storgae", "Storage")] // Swapped.
    [InlineData("storag", "Storage")]
    [InlineData("dublicate", "Duplicate files")] // Wrong.
    [InlineData("duplicat files", "Duplicate files")]
    [InlineData("duplicatefiles", "Duplicate files")]
    [InlineData("notifcations", "Notifications from apps")] // Missing.
    [InlineData("notiffication", "Notifications from apps")] // Extra.
    [InlineData("conection", "Connection")]
    [InlineData("intenret", "Connection")]
    [InlineData("wi-fi", "Connection")]
    [InlineData("why is my internet so slow", "Connection")] // Not every word has to be known.
    [InlineData("cafe", "Café Player")]
    [InlineData("ram", "Memory use")]
    public void Finds_by_name_everyday_word_and_with_a_mistake(string query, string title) => Assert.Equal(title, Found(Pages, query).FirstOrDefault());

    [Theory]
    [InlineData("zzzz")]
    [InlineData("rem")] // Short words are taken as they are.
    [InlineData("xylophone")]
    [InlineData("workjng")] // A long text is not searched for mistakes.
    public void Finds_nothing_where_nothing_fits(string query) => Assert.Empty(Found(Pages, query));

    [Fact]
    public void A_name_comes_before_an_everyday_word_and_that_before_a_text() =>
        Assert.Equal(["Disk", "Disk activity", "Storage", "Memory"], Found(Index(("Memory", "", "Files from the disk"), ("Storage", "disk", ""), ("Disk activity", "", ""), ("Disk", "", "")), "disk"));

    [Fact]
    public void Every_word_has_to_fit_when_one_entry_has_them_all() =>
        Assert.Equal(["Free space"], Found(Index(("Free space", "", ""), ("Free games", "", ""), ("Disk space", "", "")), "free space"));

    [Fact]
    public void A_half_match_in_the_second_list_does_not_stand_beside_a_full_one() =>
        Assert.Equal(["Disk full"], Index(("Disk full", "", "")).Find("disk full", Index(("Disk Cleaner", "", ""))));

    [Fact]
    public void Without_words_everything_comes_in_its_own_order()
    {
        Assert.Equal(["B", "A"], Found(Index(("B", "", ""), ("A", "", "")), "  "));
        Assert.Equal(["What changed?"], Found(Index(("Drivers", "", ""), ("What changed?", "", "")), "what"));
    }

    [Theory]
    [InlineData("memory", "memory", 0)]
    [InlineData("memroy", "memory", 1)]
    [InlineData("memry", "memory", 1)]
    [InlineData("memmory", "memory", 1)]
    [InlineData("nenory", "memory", 2)]
    [InlineData("", "abc", 3)]
    public void Counts_typing_mistakes(string typed, string word, int mistakes) => Assert.Equal(mistakes, SearchIndex<string>.Distance(typed, word));

    [Fact]
    public void A_mistake_is_forgiven_in_a_name_that_an_earlier_description_contains() =>
        Assert.Equal(["Calculator"], Found(Index(("Session", "", "calculator was open"), ("Calculator", "", "")), "calclator"));

    [Fact]
    public void A_very_long_query_is_cut_short() => Assert.Empty(Found(Pages, new string('q', 100_000)));
}
