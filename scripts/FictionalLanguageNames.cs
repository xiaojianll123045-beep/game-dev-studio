#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

internal static class FictionalLanguageNames
{
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    // Invariant IDs and real names from tech_history_languages.json, plus other well-known languages.
    private static readonly HashSet<string> CatalogNames = new(NameComparer)
    {
        "ASM", "Assembly", "Assembler", "Assembly Language", "FORTRAN", "COBOL", "BASIC", "Pascal", "C",
        "CPP", "C++", "OBJC", "Obj-C", "Objective-C", "Objective C", "Python", "Lua", "JS", "JavaScript",
        "Java", "CS", "C#", "C Sharp", "CSharp", "Swift", "Kotlin", "Rust", "Go", "Golang", "Ruby", "PHP",
        "Perl", "Raku", "Lisp", "Common Lisp", "Scheme", "Racket", "Clojure", "Haskell", "Ada", "Scala",
        "TypeScript", "TS", "ALGOL", "ALGOL 60", "ALGOL 68", "APL", "B", "BCPL", "D", "F#", "J", "R", "S",
        "Forth", "Smalltalk", "Logo", "Prolog", "Erlang", "Elixir", "OCaml", "ML", "Standard ML", "SML",
        "Dart", "Julia", "Zig", "Nim", "Crystal", "Groovy", "Scratch", "MATLAB", "Bash", "PowerShell",
        "Visual Basic", "VB", "VB.NET", "Delphi", "Object Pascal", "SQL", "PL/SQL", "PL/I", "PL/1",
        "Awk", "Tcl", "Rexx", "Modula-2", "Oberon", "Simula", "SNOBOL", "MUMPS", "ActionScript"
    };

    private static readonly string[] Teaching = ["Primer", "Lantern", "Chalk", "Quill", "Story", "Orchard", "Riddle", "Sparrow", "Pebble", "Sprout", "Sapling", "Lark"];
    private static readonly string[] Systems = ["Alloy", "Foundry", "Spindle", "Anvil", "Flint", "Rivet", "Gauge", "Crucible", "Spanner", "Axle", "Rail", "Granite"];
    private static readonly string[] Business = ["Ledger", "Tally", "Harbor", "Bureau", "Coffer", "Charter", "Guilder", "Staple", "Copper", "Parcel", "Escrow", "Docket"];
    private static readonly string[] Objects = ["Mosaic", "Facet", "Marquetry", "Truss", "Prism", "Tile", "Joinery", "Chassis", "Nacre", "Loom", "Trefoil", "Dovetail"];
    private static readonly string[] Scripting = ["Wren", "Swiftlet", "Spool", "Kite", "Glimmer", "Minnow", "Bramble", "Gannet", "Firefly", "Weft", "Wick", "Otter"];
    private static readonly string[] Functional = ["Axiom", "Helix", "Lattice", "Thistle", "Quasar", "Orbit", "Catenary", "Parabola", "Meridian", "Kepler", "Sundial", "Fermat"];
    private static readonly string[] MemorySafe = ["Bastion", "Alder", "Citadel", "Rampart", "Breakwater", "Vault", "Shield", "Bollard", "Cairn", "Bulwark", "Canopy", "Grove"];

    private static readonly string[] TeachingCodes = ["PED", "QIL", "PAX", "LEX", "LEM", "EDL", "CLH", "TAL"];
    private static readonly string[] SystemCodes = ["AXL", "FLX", "ARD", "RVT", "AL", "KRN", "GGE", "RIL"];
    private static readonly string[] BusinessCodes = ["BEX", "LGR", "TDY", "MRC", "DCT", "VLR", "COF", "TRD"];
    private static readonly string[] ObjectCodes = ["MOS", "FCT", "MUR", "RUX", "VTX", "PRM", "JNR", "TRL"];
    private static readonly string[] ScriptingCodes = ["WRN", "SPL", "KTE", "FLT", "WFT", "GNT", "WCK", "LTR"];
    private static readonly string[] FunctionalCodes = ["PL", "AXM", "HXL", "ORB", "LAT", "KPL", "MRD", "QSR"];
    private static readonly string[] MemorySafeCodes = ["BAS", "ALD", "CTL", "DKE", "VLT", "CRN", "RMP", "GRV"];

    private static readonly string[] ModernTeaching = ["Lark", "Sage", "Quill", "Fable", "Sprout", "Chalk", "Lantern", "Pebble"];
    private static readonly string[] ModernSystems = ["Flint", "Alloy", "Axle", "Rivet", "Ferro", "Crag", "Cobalt", "Anvil"];
    private static readonly string[] ModernBusiness = ["Tally", "Lira", "Mint", "Ledger", "Coffer", "Docket", "Parcel", "Corda"];
    private static readonly string[] ModernObjects = ["Loom", "Tile", "Facet", "Prism", "Nacre", "Mosaic", "Tess", "Weave"];
    private static readonly string[] ModernScripting = ["Wren", "Kite", "Wick", "Otter", "Moth", "Pipet", "Reed", "Finch"];
    private static readonly string[] ModernFunctional = ["Axiom", "Helix", "Orbit", "Quasar", "Tau", "Torus", "Sigma", "Kepler"];
    private static readonly string[] ModernMemorySafe = ["Alder", "Cairn", "Grove", "Vault", "Silt", "Cedar", "Reef", "Hedge"];

    private static readonly string[] Industrial = ["Works", "Kit", "Logic", "Link", "Net", "Port"];
    private static readonly string[] Modern = ["Flow", "Mesh", "Arc", "Forge", "Leaf", "Spring", "Field", "Beam"];

    internal static bool IsCatalogName(string? name) => name != null && CatalogNames.Contains(name.Trim());

    // The same inputs and reservations give the same name across machines and UI languages.
    // Reserve accepted names in the world-wide set supplied by the caller.
    internal static string Create(ulong worldSeed, string uniqueKey, int year, LanguageOrientation orientation, ISet<string> usedNames)
    {
        ArgumentNullException.ThrowIfNull(uniqueKey);
        ArgumentNullException.ThrowIfNull(usedNames);
        var (codes, roots, modernRoots) = orientation switch
        {
            LanguageOrientation.Teaching => (TeachingCodes, Teaching, ModernTeaching),
            LanguageOrientation.Business => (BusinessCodes, Business, ModernBusiness),
            LanguageOrientation.ObjectOriented => (ObjectCodes, Objects, ModernObjects),
            LanguageOrientation.Scripting => (ScriptingCodes, Scripting, ModernScripting),
            LanguageOrientation.Functional => (FunctionalCodes, Functional, ModernFunctional),
            LanguageOrientation.MemorySafe => (MemorySafeCodes, MemorySafe, ModernMemorySafe),
            _ => (SystemCodes, Systems, ModernSystems)
        };
        ulong hash = Hash(worldSeed, uniqueKey, year, orientation);
        var reserved = usedNames is HashSet<string> set && set.Comparer.Equals(NameComparer)
            ? set : new HashSet<string>(usedNames, NameComparer);
        bool TryReserve(string candidate) => !IsCatalogName(candidate) && !reserved.Contains(candidate) && usedNames.Add(candidate);

        // Select the format separately from the root. Probe alternative roots before changing the format.
        bool early = year < 1980;
        var stems = early ? codes : year < 2000 ? roots : modernRoots;
        var endings = year < 2000 ? Industrial : Modern;
        int formats = early ? 7 : 8;
        int firstFormat = (int)(hash % (ulong)formats);
        int firstStem = (int)((hash >> 16) % (ulong)stems.Length);
        int firstEnding = (int)((hash >> 32) % (ulong)endings.Length);
        int serial = (int)((hash >> 48) % 9) + 1;

        string Compose(int stemIndex, int format, int endingIndex)
        {
            string stem = stems[stemIndex];
            if (early)
                return format switch
                {
                    0 => FormattableString.Invariant($"{stem}-{Math.Abs(year % 100):00}"),
                    1 => FormattableString.Invariant($"{stem}/{serial}"),
                    2 => FormattableString.Invariant($"{stem}-{serial}"),
                    3 when year < 1970 => stem + "TRAN",
                    3 => FormattableString.Invariant($"{stem}/{(serial + 5) % 9 + 1}"),
                    _ => stem
                };
            if (year < 2000 && format < 2) return stem + (format == 0 ? "+" : "#");
            return format == 2 || year >= 2000 && format == 0 ? stem + endings[endingIndex] : stem;
        }

        for (int formatOffset = 0; formatOffset < formats; formatOffset++)
        for (int stemOffset = 0; stemOffset < stems.Length; stemOffset++)
        {
            string candidate = Compose((firstStem + stemOffset) % stems.Length,
                (firstFormat + formatOffset) % formats, firstEnding);
            if (TryReserve(candidate)) return candidate;
        }

        int count = stems.Length * endings.Length;
        int start = (int)(hash % (ulong)count);
        for (int offset = 0; offset < count; offset++)
        {
            int index = (start + offset) % count;
            string candidate = stems[index / endings.Length] + endings[index % endings.Length];
            if (TryReserve(candidate)) return candidate;
        }

        // A long-running campaign can exhaust a theme. Keep the natural stem and use an edition number only then.
        string first = Compose(firstStem, firstFormat, firstEnding);
        for (long edition = 2; ; edition++)
        {
            string candidate = first + " " + edition.ToString(CultureInfo.InvariantCulture);
            if (TryReserve(candidate)) return candidate;
        }
    }

    private static ulong Hash(ulong seed, string key, int year, LanguageOrientation orientation)
    {
        unchecked
        {
            ulong hash = seed ^ 14695981039346656037UL;
            foreach (char ch in key) hash = (hash ^ ch) * 1099511628211UL;
            hash = (hash ^ (uint)year) * 1099511628211UL;
            hash = (hash ^ (uint)orientation) * 1099511628211UL;
            // Mix high bits into the low bits before indexing a small pool.
            hash = (hash ^ (hash >> 30)) * 0xbf58476d1ce4e5b9UL;
            hash = (hash ^ (hash >> 27)) * 0x94d049bb133111ebUL;
            return hash ^ (hash >> 31);
        }
    }
}
