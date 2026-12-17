using System;
using System.Collections.Generic;
using System.Linq;

namespace StbcRevival
{
    // The part of the voice commands that only turns words into crew commands (no game, Unity or Vosk in it), so
    // the tests under tests/Voice.Tests compile it as it is: the English word list and Parse, the destinations'
    // data and Course/Named, and the German side in VoiceCommandsDe.cs.
    internal static partial class VoiceCommands
    {
        // The words listened for (Vosk recognises any sequence of them; anything else comes back as "[unk]"):
        // everything the game's Watson commands covered (VoiceRecognitionManager's intent/entity table).
        private static readonly string[] Vocabulary =
        {
            // helm
            "speed", "full", "half", "quarter", "impulse", "ahead", "stop", "reverse", "maximum", "go", "warp", "prepare",
            "ready", "plot", "course", "set", "engage", "punch", "jump", "make", "it", "so", "approach", "intercept",
            "close", "move", "away", "evade", "retreat", "avoid", "toward", "towards", "head", "fly", "follow", "pursue", "chase",
            // tactical
            "fire", "phasers", "phaser", "torpedoes", "torpedo", "photon", "arm", "disarm", "cease", "hold", "target",
            "targeting", "clear", "engines", "engine", "weapons", "shields", "shield", "comms", "communications",
            "disrupt", "hack", "scan", "probe", "analyze", "analyse", "analysis", "examine", "identify", "beam", "transport", "survivors", "crew",
            "aboard", "bring", "get", "evacuate", "people", "lifeforms", "rescue", "save",
            "stealth", "signature", "reduce", "quiet", "silent", "running", "cloak", "cloaked", "hunt",
            // shields
            "up", "down", "raise", "lower", "drop", "on", "off", "modulate",
            // engineering
            "power", "divert", "reroute", "balance", "balanced", "repair", "fix", "optimize", "optimise", "offense",
            "offensive", "defense", "defensive", "rescue", "sensors", "scanners", "core", "warpcore", "computer",
            "sickbay", "medical", "science", "lab", "transporter", "transporters", "everything", "systems",
            // fillers
            "the", "their", "them", "all", "enemy", "ship", "to", "our", "of",
            // Star Trek phrases (see Lore)
            "alert", "red", "yellow", "battle", "stations", "general", "quarters", "stand", "cancel", "secure",
            "evasive", "maneuvers", "manoeuvres", "pattern", "delta", "will", "at", "energize", "factor", "nine",
            "eight", "seven", "six", "five", "four", "three", "two", "one", "hit", "take", "us", "out", "lets",
            "let's", "lock", "away",
            // the captain's console: hails and the ship's status (Watson's answer_hail and toggle_status)
            "hail", "hails", "hailing", "answer", "respond", "reply", "channel", "frequencies", "open", "screen",
            "status", "report", "damage",
            // destinations: "set course for <system>" (the warp map's names are added when you press the button)
            "for", "destination", "nearest", "closest", "system",
        };

        private static string lastPrepared; // "Warp" or "Impulse": what a bare "engage" / "make it so" engages

        // Words → the game's crew command (AI.BHPPPGKNAHK names), by key words as Watson's intents did:
        // "lower the shields", "shields down" and "drop shields" all lower them. Checked in an order that keeps
        // "repair shields", "power to shields" and "target shields" from being plain shield orders. Null when
        // nothing fits.
        internal static string Parse(string text)
        {
            var w = new HashSet<string>((text ?? "").Split(' ').Where(x => x.Length > 0 && x != "[unk]"));
            if (w.Count == 0) return null;
            Func<string[], bool> any = list => list.Any(w.Contains);
            if (Course(w, any) is string course) return course; // before "warp factor four" and the like: a named place wins
            if (Lore(w, any) is string lore) return lore;
            bool shields = any(new[] { "shields", "shield" }), engines = any(new[] { "engines", "engine" });
            bool weapons = any(new[] { "weapons", "phasers", "phaser" }), torpedoes = any(new[] { "torpedoes", "torpedo", "photon" });
            bool warp = any(new[] { "warp" }) && !w.Contains("core"), impulse = w.Contains("impulse");

            if (any(new[] { "cease", "hold" })) return any(new[] { "target", "targeting" }) ? "CeaseTargeting" : "CeaseFire";
            if (w.Contains("clear") && any(new[] { "target", "targeting" })) return "CeaseTargeting";

            // Helm travel: prepare / engage warp or impulse.
            if (any(new[] { "prepare", "ready", "plot", "course", "set" }) && (warp || impulse))
                return Remember(warp ? "PrepareWarp" : "PrepareImpulse");
            if (any(new[] { "engage", "punch", "jump" }) || (w.Contains("so") && any(new[] { "make", "it" }))) // "make it so", even if "make" is lost
            {
                if (warp) return "EngageWarp";
                if (impulse) return "EngageImpulse";
                if (any(new[] { "target", "enemy" })) return "EngageTarget";
                return lastPrepared != null ? "Engage" + lastPrepared : "EngageWarp"; // Picard's "Engage": go to warp
            }
            if (warp && !any(new[] { "repair", "fix", "power", "optimize", "optimise" })) return Remember("PrepareWarp");

            // Engineering.
            if (any(new[] { "repair", "fix" }))
                return engines ? "RepairEngines" : shields ? "RepairShields" : torpedoes ? "RepairTorpedoes" : weapons ? "RepairPhasers"
                    : any(new[] { "warpcore", "core" }) || w.Contains("warp") ? "RepairWarpcore" : any(new[] { "sensors", "scanners" }) ? "RepairSensors"
                    : any(new[] { "science", "lab" }) ? "RepairScience" : any(new[] { "transporter", "transporters" }) ? "RepairTransporter"
                    : w.Contains("computer") ? "RepairComputerCore" : any(new[] { "sickbay", "medical" }) ? "RepairSickbay" : "RepairBalanced";
            if (any(new[] { "power", "divert", "reroute" }))
                return engines ? "PowerToEngines" : shields ? "PowerToShields" : weapons ? "PowerToPhasers" : "PowerBalanced";
            if (any(new[] { "optimize", "optimise" }))
                return any(new[] { "offense", "offensive" }) || weapons || torpedoes ? "OptimizeWeapons"
                    : any(new[] { "defense", "defensive" }) || shields ? "OptimizeShields" : engines ? "OptimizeEngines"
                    : any(new[] { "rescue", "transporter", "transporters" }) ? "OptimizeTransporter"
                    : any(new[] { "sensors", "scanners" }) ? "OptimizeScanners" : w.Contains("computer") ? "OptimzeComputerCore" : "OptimizeBalanced";
            if (any(new[] { "balance", "balanced" })) return "PowerBalanced";

            // Science and special orders.
            if (any(new[] { "disrupt", "hack" }))
                return engines ? "DisruptEngines" : shields ? "DisruptShields" : weapons ? "DisruptWeapons"
                    : any(new[] { "comms", "communications" }) ? "DisruptComms" : null;
            if (any(new[] { "analyze", "analyse", "analysis", "examine", "identify" })) return "AnalyseTarget";
            bool target = any(new[] { "target", "targeting" });
            if (target && (engines || shields || weapons)) return engines ? "TargetEngines" : shields ? "TargetShields" : "TargetWeapons";
            // Beaming: "beam the survivors aboard", "transport them", "evacuate the crew", "bring them aboard"...
            if (any(new[] { "beam", "transport", "evacuate", "energize" }) || (any(new[] { "survivors", "crew", "people", "lifeforms" })
                && any(new[] { "rescue", "bring", "get", "aboard", "up", "save" })) || (w.Contains("aboard") && any(new[] { "bring", "get", "them" })))
                return "TransportFromTarget";
            if (any(new[] { "scan", "probe" })) return "ScanTarget";
            if (any(new[] { "cloak", "cloaked", "hunt" })) return "CloakHunt";
            if (any(new[] { "stealth", "signature", "quiet", "silent" })) return "ReduceSignature";

            // Tactical.
            if (shields)
                return w.Contains("modulate") ? "ModulateShields" : any(new[] { "down", "lower", "drop", "off" }) ? "LowerShields" : "RaiseShields";
            if (w.Contains("disarm")) return "DisarmTorpedoes";
            if (w.Contains("arm")) return "ArmTorpedoes";
            if (w.Contains("fire")) return torpedoes ? "FireTorpedoes" : "FirePhasers";

            // Helm movement and speed.
            // "Follow the target": the game has no follow order; Move To is the nearest (and "follow" has to be listened
            // for, or it's heard as "full", full speed).
            if (any(new[] { "approach", "intercept", "close", "toward", "towards", "follow", "pursue", "chase" })) return "MoveTo";
            if (any(new[] { "away", "evade", "retreat", "avoid" })) return "MoveAwayFrom";
            if (target && any(new[] { "move", "head", "fly", "go" })) return "MoveTo"; // "move to the target", "head for the target"
            if (w.Contains("stop")) return "SetSpeedStop";
            if (w.Contains("reverse")) return "SetSpeedReverse";
            if (w.Contains("half")) return "SetSpeedHalf";
            if (w.Contains("quarter")) return "SetSpeedQuarter";
            if (any(new[] { "full", "maximum", "ahead", "speed", "go" }) || impulse) return "SetSpeedFull";
            // A bare "target" (or "analyse the target", with "analyse" lost): analyse it. Last, so "approach the
            // target", "scan the target" and the like get their own orders.
            return target ? "AnalyseTarget" : null;
        }

        // Orders from Star Trek that the game's Watson commands never had, as one or more crew commands
        // (comma-separated): checked before the regular orders. Null: not one of these.
        private static string Lore(HashSet<string> w, Func<string[], bool> any)
        {
            bool alert = w.Contains("alert") || (w.Contains("battle") && w.Contains("stations")) || (w.Contains("general") && w.Contains("quarters"));
            if (any(new[] { "cancel", "secure" }) && alert || (w.Contains("stand") && w.Contains("down")))
                return "RedAlertOff,LowerShields,DisarmTorpedoes";               // "Stand down red alert"
            if (alert && w.Contains("yellow")) return "RaiseShields";            // "Yellow alert"
            if (alert) return "RedAlertOn,RaiseShields,ArmTorpedoes";            // "Red alert", "Battle stations"
            if (w.Contains("fire") && w.Contains("will")) return "FirePhasers,FireTorpedoes"; // "Fire at will"
            if (w.Contains("evasive")) return "MoveAwayFrom";                    // "Evasive maneuvers, pattern delta"
            if (w.Contains("energize")) return "TransportFromTarget";            // "Energize"
            if (any(new[] { "hail", "hails", "hailing", "frequencies", "channel" }) || (w.Contains("on") && w.Contains("screen"))
                || (any(new[] { "answer", "respond", "reply" }) && !any(new[] { "fire", "shields", "shield" })))
                return "AnswerHail";                                             // "Answer the hail", "On screen", "Open a channel"
            if (any(new[] { "status", "report" }) && !any(new[] { "scan", "analyze", "analyse" }))
                return "StatusReport";                                           // "Status report", "Damage report"
            if (w.Contains("warp") && w.Contains("out") && any(new[] { "drop", "take" })) return "SetSpeedStop"; // "Drop out of warp"
            if (w.Contains("warp") && (any(new[] { "factor", "maximum", "speed", "go", "nine", "eight", "seven", "six", "five", "four",
                                                    "three", "two", "one" })))
                return "EngageWarp";                                             // "Maximum warp", "Warp factor nine", "Go to warp"
            if (w.Contains("hit") && w.Contains("it")) return lastPrepared != null ? "Engage" + lastPrepared : "EngageWarp"; // "Hit it"
            if (w.Contains("take") && w.Contains("us") && w.Contains("out")) return "SetSpeedFull"; // "Take us out"
            if (w.Contains("lock") && any(new[] { "phasers", "phaser", "torpedoes", "weapons", "target" })) return "EngageTarget"; // "Lock phasers"
            return null;
        }

        // ---- Destinations: "set course for <system>" ------------------------------------------------------
        // Watson never had these: its warp orders went wherever the map already pointed. The names come from the
        // helm's warp map (WarpPanel) when the button goes down, and Vosk listens for their words too.

        private sealed class Destination
        {
            public object Location;   // the map's WarpMapLocation
            public string Name;       // as the map shows it
            public string[] Words;    // the name's words Vosk can listen for
            public float Distance;    // on the map, from where you are
        }

        private static List<Destination> destinations = new List<Destination>(); // taken on the main thread

        /// <summary>Leaving the bridge: the warp map's and the system map's entries are let go. They're the last
        /// mission's map objects, destroyed with its bridge, and held here they kept its whole warp map alive (over
        /// 10,000 objects, 7.5 MB, after one Patrol).</summary>
        internal static void ForgetMaps()
        {
            destinations = new List<Destination>();
            places = new List<Destination>();
        }
        private static readonly string[] CourseWords = { "course", "plot", "set", "destination", "head", "warp", "go", "take", "fly" };

        // The destination named (or the nearest one), as "Course:<index>" plus warp prepared; with "engage" or
        // "make it so" in the same breath, warp engaged too; with "impulse", a place in this system the same way
        // ("Impulse:<index>", impulse prepared). Null: no destination heard.
        private static string Course(HashSet<string> w, Func<string[], bool> any)
        {
            // "Impulse to <place>": a place in this system (Impulse:<index>), never a warp course.
            if (any(ImpulseNow))
            {
                int place = Named(places, w, any, nearestOnTie: true);
                if (place < 0) return null;
                lastPrepared = "Impulse";
                return $"Impulse:{place},PrepareImpulse" + (WantsEngage(w) ? ",EngageImpulse" : "");
            }
            var list = destinations;
            if (german && (w.Contains("zwo") || w.Contains("ein")))
            {
                // "zwo" is "zwei" and "ein" "eins", as the names' numerals are (NameWords): without it "Theta Novae zwo" ties.
                w = new HashSet<string>(w);
                if (w.Contains("zwo")) w.Add("zwei");
                if (w.Contains("ein")) w.Add("eins");
            }
            if (list.Count == 0 || !any(CourseWordsNow) && !any(CourseForNow)) return null;
            int best = Named(list, w, any);
            if (best < 0) return null;
            lastPrepared = "Warp";
            return $"Course:{best},PrepareWarp" + (WantsEngage(w) ? ",EngageWarp" : "");
        }

        // The destination named (or the nearest one, if asked): its index, or -1. Two names heard equally well: the
        // nearer one with nearestOnTie (several places share a name, "Planetary Orbit"), else no answer.
        private static int Named(List<Destination> list, HashSet<string> w, Func<string[], bool> any, bool nearestOnTie = false)
        {
            if (list.Count == 0) return -1;
            int best = -1;
            if (any(NearestNow))
            {
                for (int i = 0; i < list.Count; i++)
                    if (best < 0 || list[i].Distance < list[best].Distance) best = i;
            }
            else
            {
                // The most of a name's words heard wins, then the most of its words (a number alone, "four" for "IV",
                // isn't enough): "planetary orbit venov one" is Venov I's planetary orbit, "venov one" Venov I itself.
                int topHeard = 0;
                double top = 0;
                bool tie = false;
                for (int i = 0; i < list.Count; i++)
                {
                    if (!list[i].Words.Any(x => w.Contains(x) && !NumbersNow.Contains(x))) continue;
                    int heard = list[i].Words.Count(w.Contains);
                    double score = (double)heard / list[i].Words.Length;
                    if (heard > topHeard || heard == topHeard && score > top) { topHeard = heard; top = score; best = i; tie = false; }
                    else if (heard == topHeard && score == top)
                    {
                        if (!nearestOnTie) tie = true;
                        else if (list[i].Distance < list[best].Distance) best = i;
                    }
                }
                if (topHeard == 0 || tie) return -1;
            }
            return best;
        }


        private static List<Destination> places = new List<Destination>(); // taken on the main thread

        private static readonly HashSet<string> Numbers = new HashSet<string> { "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

        // "Theta Novae IV" → theta, novae, four: lower case, letters only, Roman and Arabic numerals as words (a
        // longer number digit by digit).
        private static string[] NameWords(string name)
        {
            var n = NumberNamesNow;
            var numbers = new Dictionary<string, string>
            {
                { "i", n[0] }, { "ii", n[1] }, { "iii", n[2] }, { "iv", n[3] }, { "v", n[4] }, { "vi", n[5] },
                { "vii", n[6] }, { "viii", n[7] }, { "ix", n[8] }, { "1", n[0] }, { "2", n[1] }, { "3", n[2] },
                { "4", n[3] }, { "5", n[4] }, { "6", n[5] }, { "7", n[6] }, { "8", n[7] }, { "9", n[8] },
            };
            var words = new List<string>();
            foreach (var raw in name.ToLowerInvariant().Split(' ', '-', '\'', '.', ','))
            {
                if (raw.Length == 0) continue;
                if (numbers.TryGetValue(raw, out var number)) words.Add(number);
                else if (raw.All(char.IsDigit)) // "MR-401": four, zero, one
                    words.AddRange(raw.Select(c => c == '0' ? (german ? "null" : "zero") : n[c - '1']));
                else if (raw.All(c => c >= 'a' && c <= 'z') && raw != "system") words.Add(raw);
            }
            return words.Distinct().ToArray();
        }

        private static string Remember(string prepare)
        {
            lastPrepared = prepare.Substring("Prepare".Length);
            return prepare;
        }
    }
}
