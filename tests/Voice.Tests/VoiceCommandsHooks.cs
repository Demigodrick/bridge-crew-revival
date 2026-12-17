namespace StbcRevival;

// What the game side of VoiceCommands (src/VoiceCommands.cs) gives the parser, for the tests: the language, and the
// warp map's and system map's entries.
internal static partial class VoiceCommands
{
    internal static bool TestGerman;

    private static bool german => TestGerman;

    internal static void Reset(bool germanOn)
    {
        TestGerman = germanOn;
        ForgetMaps();
        lastPrepared = null;
    }

    internal static void SetDestinations(params string[] names) =>
        destinations = names.Select((n, i) => new Destination { Location = n, Name = n, Words = NameWords(n), Distance = 10 + i }).ToList();

    internal static void SetPlaces(params (string Name, float Distance)[] spots) =>
        places = spots.Select(s => new Destination { Location = s.Name, Name = s.Name, Words = NameWords(s.Name), Distance = s.Distance }).ToList();

    internal static string[] WordsOf(string name) => NameWords(name);
    internal static string[] GermanWords => WordsDe;
    internal static string[] EnglishWords => Vocabulary;
    internal static string Say(string text) => ParseNow(text, null);
}
