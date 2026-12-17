using StbcRevival;

namespace Voice.Tests;

// The spoken orders in German turn into the same crew commands as the English ones. The input is what Vosk hands
// over: lower-case words from the word list, "[unk]" for what it didn't know.
[Collection("VoiceCommands")]
public class VoiceCommandsDeTests : IDisposable
{
    public VoiceCommandsDeTests() => VoiceCommands.Reset(true);
    public void Dispose() => VoiceCommands.Reset(false);

    static string? De(string text) => VoiceCommands.ParseDe(text);

    // ---- one order each, as VOICE-DE.md lists them ----

    [Theory]
    [InlineData("volle kraft voraus", "SetSpeedFull")]
    [InlineData("halbe impuls kraft", "SetSpeedHalf")]
    [InlineData("viertel impuls", "SetSpeedQuarter")]
    [InlineData("stopp", "SetSpeedStop")]
    [InlineData("alle maschinen stopp", "SetSpeedStop")]
    [InlineData("rückwärts", "SetSpeedReverse")]
    [InlineData("langsamer", "SetSpeedHalf")]
    [InlineData("beschleunigen", "SetSpeedFull")]
    [InlineData("bring uns hier raus", "SetSpeedFull")]
    public void Speed(string said, string order) => Assert.Equal(order, De(said));

    [Theory]
    [InlineData("warp vorbereiten", "PrepareWarp")]
    [InlineData("impuls vorbereiten", "PrepareImpulse")]
    [InlineData("kurs setzen warp", "PrepareWarp")]
    [InlineData("warp aktivieren", "EngageWarp")]
    [InlineData("impuls aktivieren", "EngageImpulse")]
    [InlineData("warp neun", "EngageWarp")]
    [InlineData("warp geschwindigkeit", "EngageWarp")]
    [InlineData("gehe auf warp", "EngageWarp")]
    [InlineData("warp zwo", "EngageWarp")]
    [InlineData("warp verlassen", "SetSpeedStop")]
    [InlineData("aus dem warp fallen", "SetSpeedStop")]
    public void WarpAndImpulse(string said, string order) => Assert.Equal(order, De(said));

    [Theory]
    [InlineData("schilde hoch", "RaiseShields")]
    [InlineData("schilde hochfahren", "RaiseShields")]
    [InlineData("schilde aktivieren", "RaiseShields")]
    [InlineData("schilde runter", "LowerShields")]
    [InlineData("schutzschilde senken", "LowerShields")]
    [InlineData("schutzschilde abschalten", "LowerShields")]
    [InlineData("schilde modulieren", "ModulateShields")]
    public void Shields(string said, string order) => Assert.Equal(order, De(said));

    [Theory]
    [InlineData("phaser feuern", "FirePhasers")]
    [InlineData("feuer eröffnen", "FirePhasers")]
    [InlineData("torpedos abfeuern", "FireTorpedoes")]
    [InlineData("feuer frei", "FirePhasers,FireTorpedoes")]
    [InlineData("feuer einstellen", "CeaseFire")]
    [InlineData("nicht schießen", "CeaseFire")]
    [InlineData("feuerpause", "CeaseFire")]
    [InlineData("waffenruhe", "CeaseFire")]
    [InlineData("ziel erfassung aufheben", "CeaseTargeting")] // "zielerfassung" is heard as two words
    [InlineData("torpedos scharf machen", "ArmTorpedoes")]
    [InlineData("torpedos laden", "ArmTorpedoes")]
    [InlineData("torpedos entschärfen", "DisarmTorpedoes")]
    [InlineData("torpedos sichern", "DisarmTorpedoes")]
    public void Weapons(string said, string order) => Assert.Equal(order, De(said));

    [Theory]
    [InlineData("triebwerke anvisieren", "TargetEngines")]
    [InlineData("schilde anvisieren", "TargetShields")]
    [InlineData("waffen anvisieren", "TargetWeapons")]
    [InlineData("ziel analysieren", "AnalyseTarget")]
    [InlineData("ziel scannen", "ScanTarget")]
    [InlineData("triebwerke stören", "DisruptEngines")]
    [InlineData("schilde stören", "DisruptShields")]
    [InlineData("waffen stören", "DisruptWeapons")]
    [InlineData("kommunikation stören", "DisruptComms")]
    [InlineData("überlebende an bord beamen", "TransportFromTarget")]
    [InlineData("überlebende retten", "TransportFromTarget")]
    [InlineData("hochbeamen", null)] // "hoch beamen" is how the small model hears it; one word it doesn't know
    [InlineData("hoch beamen", "TransportFromTarget")]
    [InlineData("getarnte schiffe jagen", "CloakHunt")]
    [InlineData("signatur reduzieren", "ReduceSignature")]
    public void TargetAndScience(string said, string? order) => Assert.Equal(order, De(said));

    [Theory]
    [InlineData("dem ziel annähern", "MoveTo")]
    [InlineData("abfangen", "MoveTo")]
    [InlineData("ziel verfolgen", "MoveTo")]
    [InlineData("dem ziel folgen", "MoveTo")]
    [InlineData("kurs auf das ziel", "MoveTo")]
    [InlineData("rückzug", "MoveAwayFrom")]
    [InlineData("flucht", "MoveAwayFrom")]
    [InlineData("ausweichmanöver", "MoveAwayFrom")]
    [InlineData("nichts wie weg fliegen", "MoveAwayFrom")]
    public void ApproachAndRetreat(string said, string order) => Assert.Equal(order, De(said));

    [Theory]
    [InlineData("energie auf die schilde", "PowerToShields")]
    [InlineData("energie auf triebwerke umleiten", "PowerToEngines")]
    [InlineData("energie auf phaser leiten", "PowerToPhasers")]
    [InlineData("energie ausgleichen", "PowerBalanced")]
    [InlineData("schilde reparieren", "RepairShields")]
    [InlineData("warp kern reparieren", "RepairWarpcore")]
    [InlineData("triebwerke reparieren", "RepairEngines")]
    [InlineData("torpedos reparieren", "RepairTorpedoes")]
    [InlineData("phaser reparieren", "RepairPhasers")]
    [InlineData("sensoren reparieren", "RepairSensors")]
    [InlineData("reparieren", "RepairBalanced")]
    [InlineData("offensive optimieren", "OptimizeWeapons")]
    [InlineData("schilde optimieren", "OptimizeShields")]
    [InlineData("triebwerke optimieren", "OptimizeEngines")]
    [InlineData("schilde verbessern", "OptimizeShields")]
    [InlineData("optimieren", "OptimizeBalanced")]
    public void Engineering(string said, string order) => Assert.Equal(order, De(said));

    [Theory]
    [InlineData("roter alarm", "RedAlertOn,RaiseShields,ArmTorpedoes")]
    [InlineData("alarmstufe rot", "RedAlertOn,RaiseShields,ArmTorpedoes")]
    [InlineData("alle mann auf gefechts station", "RedAlertOn,RaiseShields,ArmTorpedoes")]
    [InlineData("gelber alarm", "RaiseShields")]
    [InlineData("alarm aufheben", "RedAlertOff,LowerShields,DisarmTorpedoes")]
    [InlineData("alarm beenden", "RedAlertOff,LowerShields,DisarmTorpedoes")]
    [InlineData("entwarnung", "RedAlertOff,LowerShields,DisarmTorpedoes")]
    [InlineData("auf den schirm", "AnswerHail")]
    [InlineData("kanal öffnen", "AnswerHail")]
    [InlineData("gruß frequenzen öffnen", "AnswerHail")]
    [InlineData("statusbericht", null)] // one word the model doesn't have; heard as "status bericht"
    [InlineData("status bericht", "StatusReport")]
    [InlineData("lagebericht", "StatusReport")]
    [InlineData("transporter energie", "TransportFromTarget")]
    public void Bridge(string said, string? order) => Assert.Equal(order, De(said));

    // ---- engage: what a bare "engage" does depends on what was prepared last ----

    [Fact]
    public void EnergieAloneEngagesWhatWasPrepared()
    {
        Assert.Equal("EngageWarp", De("energie")); // nothing prepared: warp, as Picard
        De("impuls vorbereiten");
        Assert.Equal("EngageImpulse", De("energie"));
        De("warp vorbereiten");
        Assert.Equal("EngageWarp", De("machen sie es so"));
        De("impuls vorbereiten");
        Assert.Equal("EngageImpulse", De("tun sie es"));
    }

    [Fact]
    public void EnergieWithSomethingElseIsNotEngage()
    {
        Assert.Equal("PowerToShields", De("energie auf die schilde"));
    }

    // ---- nothing, or nothing deliberate ----

    [Theory]
    [InlineData("")]
    [InlineData("[unk]")]
    [InlineData("[unk] [unk]")]
    [InlineData("die der und")]
    [InlineData("los")]
    [InlineData("weg")]
    [InlineData("voll")]
    [InlineData("halt")]
    [InlineData("näher")]
    [InlineData("zurück")]
    [InlineData("verteilen")]
    [InlineData("verbessern")]
    public void NothingDeliberateIsNoOrder(string said) => Assert.Null(De(said));

    [Fact]
    public void NullIsNoOrder() => Assert.Null(De(null!));

    [Fact]
    public void UnknownWordsAroundAnOrderDontMatter() =>
        Assert.Equal("RaiseShields", De("[unk] schilde [unk] hoch [unk]"));

    // Key words are whole words: the order of the words and the words around them don't change what's meant.
    [Fact]
    public void WordOrderDoesNotMatter() =>
        Assert.Equal(De("schilde hoch"), De("hoch schilde"));

    // ---- Course and impulse places ----

    [Fact]
    public void CourseToANamedSystem()
    {
        VoiceCommands.SetDestinations("Theta Novae", "Venov I", "Venov II");
        Assert.Equal("Course:0,PrepareWarp", De("kurs auf theta novae setzen"));
        Assert.Equal("Course:0,PrepareWarp,EngageWarp", De("kurs auf theta novae setzen energie"));
        Assert.Equal("Course:0,PrepareWarp,EngageWarp", De("kurs auf theta novae setzen machen sie es so"));
    }

    [Fact]
    public void CourseToTheNearest()
    {
        VoiceCommands.SetDestinations("Far", "Near", "Mid");
        Assert.Equal("Course:0,PrepareWarp", De("warp zum nächsten system")); // Distance is 10 + index here: the first
    }

    [Fact]
    public void CourseNumbersAreSaidInGermanAndZwoIsZwei()
    {
        VoiceCommands.SetDestinations("Venov I", "Venov II");
        Assert.Equal("Course:1,PrepareWarp", De("kurs auf venov zwei"));
        Assert.Equal("Course:1,PrepareWarp", De("kurs auf venov zwo"));
        Assert.Equal("Course:0,PrepareWarp", De("kurs auf venov eins"));
        Assert.Equal("Course:0,PrepareWarp", De("kurs auf venov ein"));
    }

    [Fact]
    public void TwoSystemsHeardEquallyWellIsNoCourse()
    {
        VoiceCommands.SetDestinations("Venov I", "Venov II");
        Assert.NotEqual("Course:0,PrepareWarp", De("kurs auf venov"));
        Assert.NotEqual("Course:1,PrepareWarp", De("kurs auf venov"));
    }

    [Fact]
    public void ACourseNeedsAMentionedPlaceElseTheOrderIsPlainWarp()
    {
        VoiceCommands.SetDestinations("Theta Novae");
        Assert.Equal("PrepareWarp", De("kurs setzen warp"));
    }

    [Fact]
    public void ImpulseToAPlaceInTheSystem()
    {
        VoiceCommands.SetPlaces(("Planetary Orbit", 5f), ("Starbase", 9f));
        Assert.Equal("Impulse:1,PrepareImpulse", De("impuls zu starbase"));
        Assert.Equal("Impulse:1,PrepareImpulse,EngageImpulse", De("impuls zu starbase energie"));
    }

    [Fact]
    public void ImpulseToAnUnknownPlaceDoesNothing()
    {
        VoiceCommands.SetPlaces(("Starbase", 9f));
        Assert.Equal("SetSpeedFull", De("impuls zu mars")); // no place heard: plain impulse, full speed, as in English
    }

    [Fact]
    public void PlacesSharingANameGoToTheNearer()
    {
        VoiceCommands.SetPlaces(("Planetary Orbit", 30f), ("Planetary Orbit", 4f));
        Assert.Equal("Impulse:1,PrepareImpulse", De("impuls zu planetary orbit"));
    }

    [Fact]
    public void ForgettingTheMapsEmptiesBothLists()
    {
        VoiceCommands.SetDestinations("Theta Novae");
        VoiceCommands.SetPlaces(("Starbase", 1f));
        VoiceCommands.ForgetMaps();
        Assert.NotEqual("Course:0,PrepareWarp", De("kurs auf theta novae setzen"));
        Assert.Equal("SetSpeedFull", De("impuls zu starbase")); // no places left: plain impulse
    }

    [Fact]
    public void NameWordsAreLowerCaseLettersAndGermanNumerals()
    {
        Assert.Equal(new[] { "theta", "novae", "vier" }, VoiceCommands.WordsOf("Theta Novae IV"));
        Assert.Equal(new[] { "mr", "vier", "null", "eins" }, VoiceCommands.WordsOf("MR-401"));
        Assert.Equal(new[] { "alpha", "zwei" }, VoiceCommands.WordsOf("Alpha 2"));
    }

    // ---- several orders in one go ----

    static string Json(params (string Word, double Start, double End)[] words) =>
        "{\"result\":[" + string.Join(",", words.Select(w => FormattableString.Invariant(
            $"{{\"conf\":1,\"end\":{w.End},\"start\":{w.Start},\"word\":\"{w.Word}\"}}"))) + "],\"text\":\"" +
        string.Join(" ", words.Select(w => w.Word)) + "\"}";

    static string? Spoken(params (string Word, double Start, double End)[] words) =>
        VoiceCommands.ParseSpoken(string.Join(" ", words.Select(w => w.Word)), Json(words));

    [Fact]
    public void ApauseBetweenTwoOrdersMakesTwo() =>
        Assert.Equal("RaiseShields,ArmTorpedoes",
            Spoken(("schilde", 0.0, 0.4), ("hoch", 0.4, 0.7), ("torpedos", 1.5, 2.0), ("scharf", 2.0, 2.4)));

    [Fact]
    public void AnOrderAndRedAlertAreTwoOrders() =>
        Assert.Equal("RaiseShields,RedAlertOn,RaiseShields,ArmTorpedoes",
            Spoken(("schilde", 0.0, 0.4), ("hoch", 0.4, 0.7), ("roter", 1.5, 1.8), ("alarm", 1.8, 2.2)));

    [Fact]
    public void NoPauseIsOneOrder() =>
        Assert.Equal("RaiseShields", Spoken(("schilde", 0.0, 0.4), ("hoch", 0.5, 0.8)));

    [Fact]
    public void APauseInsideOneOrderStaysOne() =>
        Assert.Equal("LowerShields", Spoken(("schilde", 0.0, 0.4), ("runter", 1.5, 1.9)));

    [Fact]
    public void TwoPartsOfTheSameOrderAreOne() =>
        Assert.Equal("RaiseShields", Spoken(("schilde", 0.0, 0.4), ("hoch", 1.2, 1.5), ("schilde", 2.5, 2.9), ("hoch", 3.0, 3.3)));

    [Fact]
    public void UpToFourOrdersFiveFallBackToTheWhole()
    {
        var four = Spoken(("schilde", 0, .3), ("hoch", .3, .6), ("torpedos", 1.5, 1.8), ("scharf", 1.8, 2.1),
            ("roter", 3, 3.3), ("alarm", 3.3, 3.6), ("status", 4.5, 4.8), ("bericht", 4.8, 5.1));
        Assert.Equal("RaiseShields,ArmTorpedoes,RedAlertOn,RaiseShields,ArmTorpedoes,StatusReport", four);
        var five = Spoken(("schilde", 0, .3), ("hoch", .3, .6), ("torpedos", 1.5, 1.8), ("scharf", 1.8, 2.1),
            ("stopp", 3, 3.3), ("roter", 4.5, 4.8), ("alarm", 4.8, 5.1), ("kanal", 6, 6.3), ("öffnen", 6.3, 6.6));
        Assert.Equal(De("schilde hoch torpedos scharf stopp roter alarm kanal öffnen"), five);
    }

    [Fact]
    public void WithoutWordTimesTheWholeIsParsed() =>
        Assert.Equal("RaiseShields", VoiceCommands.ParseSpoken("schilde hoch", null));

    // ---- the word list ----

    [Fact]
    public void TheWordListHasNoDuplicatesAndNoCapitals()
    {
        var words = VoiceCommands.GermanWords;
        Assert.Equal(words.Length, words.Distinct().Count());
        Assert.All(words, w => Assert.Equal(w, w.ToLowerInvariant()));
        Assert.All(words, w => Assert.False(string.IsNullOrWhiteSpace(w)));
    }

    // The recogniser can only ever say words from the list, so a key word that isn't in it can never be matched.
    [Theory]
    [InlineData("schilde", "hoch", "runter", "feuer", "torpedos", "alarm", "warp", "impuls", "energie", "reparieren", "optimieren",
        "stopp", "voraus", "annähern", "rückwärts", "schirm", "status", "bericht", "kanal", "beamen", "überlebende")]
    public void TheKeyWordsAreInTheWordList(params string[] needed)
    {
        // "hoch" and "runter" are carry/direction words: all must be listened for.
        Assert.All(needed, w => Assert.Contains(w, VoiceCommands.GermanWords));
    }

    [Fact]
    public void EveryNumeralIsInTheWordList() =>
        Assert.All(new[] { "eins", "zwei", "zwo", "drei", "vier", "fünf", "sechs", "sieben", "acht", "neun", "zehn" },
            w => Assert.Contains(w, VoiceCommands.GermanWords));
}

// English stays as it was: the same crew commands, spoken in English.
[Collection("VoiceCommands")]
public class VoiceCommandsEnTests : IDisposable
{
    public VoiceCommandsEnTests() => VoiceCommands.Reset(false);
    public void Dispose() => VoiceCommands.Reset(false);

    [Theory]
    [InlineData("shields up", "RaiseShields")]
    [InlineData("lower the shields", "LowerShields")]
    [InlineData("fire phasers", "FirePhasers")]
    [InlineData("fire torpedoes", "FireTorpedoes")]
    [InlineData("red alert", "RedAlertOn,RaiseShields,ArmTorpedoes")]
    [InlineData("yellow alert", "RaiseShields")]
    [InlineData("stand down red alert", "RedAlertOff,LowerShields,DisarmTorpedoes")]
    [InlineData("fire at will", "FirePhasers,FireTorpedoes")]
    [InlineData("prepare warp", "PrepareWarp")]
    [InlineData("engage", "EngageWarp")]
    [InlineData("impulse", "SetSpeedFull")]
    [InlineData("full impulse", "SetSpeedFull")]
    [InlineData("half impulse", "SetSpeedHalf")]
    [InlineData("stop", "SetSpeedStop")]
    [InlineData("follow the target", "MoveTo")]
    [InlineData("status report", "StatusReport")]
    [InlineData("repair shields", "RepairShields")]
    [InlineData("scan the target", "ScanTarget")]
    public void SameOrdersInEnglish(string said, string order) => Assert.Equal(order, VoiceCommands.Parse(said));

    [Fact]
    public void ImpulseToAPlace()
    {
        VoiceCommands.SetPlaces(("Starbase", 9f));
        Assert.Equal("Impulse:0,PrepareImpulse", VoiceCommands.Parse("impulse to starbase"));
    }

    [Fact]
    public void ParseNowFollowsTheLanguage()
    {
        Assert.Equal("RaiseShields", VoiceCommands.Say("shields up"));
        VoiceCommands.Reset(true);
        Assert.Equal("RaiseShields", VoiceCommands.Say("schilde hoch"));
    }

    // German and English give the same crew command for the same order.
    [Theory]
    [InlineData("schilde hoch", "shields up")]
    [InlineData("schilde runter", "shields down")]
    [InlineData("phaser feuern", "fire phasers")]
    [InlineData("torpedos feuern", "fire torpedoes")]
    [InlineData("roter alarm", "red alert")]
    [InlineData("warp vorbereiten", "prepare warp")]
    [InlineData("impuls vorbereiten", "prepare impulse")]
    [InlineData("stopp", "stop")]
    [InlineData("rückwärts", "reverse")]
    [InlineData("status bericht", "status report")]
    [InlineData("schilde reparieren", "repair shields")]
    [InlineData("ziel scannen", "scan target")]
    public void GermanAndEnglishAgree(string german, string english)
    {
        VoiceCommands.Reset(true);
        var de = VoiceCommands.ParseDe(german);
        VoiceCommands.Reset(false);
        Assert.Equal(VoiceCommands.Parse(english), de);
    }
}
