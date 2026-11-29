using Hymns.Core.Music;

namespace Hymns.Tests;

static class TestData
{
    /// <summary>The app's bundled songs (src\Hymns.App\Seed), found by walking up from the test folder.</summary>
    public static string SeedFolder
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Hymns.App", "Seed"))) dir = dir.Parent;
            return dir == null ? throw new DirectoryNotFoundException("Seed folder not found") : Path.Combine(dir.FullName, "src", "Hymns.App", "Seed");
        }
    }

    public static string SeedXml(string collection, string slug) =>
        MusicXml.ReadText(File.ReadAllBytes(Path.Combine(SeedFolder, collection, slug + ".mxl")));

    /// <summary>A small SATB hymn-style score: two parts, voices 1/2, a chord, two verses, an intro bracket.</summary>
    public const string Satb = """
        <?xml version="1.0" encoding="UTF-8"?>
        <score-partwise version="3.1">
          <work><work-title>Test Hymn</work-title></work>
          <part-list>
            <score-part id="P1"><part-name>Treble</part-name></score-part>
            <score-part id="P2"><part-name>Bass</part-name></score-part>
          </part-list>
          <part id="P1">
            <measure number="1">
              <attributes><divisions>1</divisions><key><fifths>0</fifths><mode>major</mode></key><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>G</sign><line>2</line></clef></attributes>
              <direction><direction-type><words>⌜</words></direction-type></direction>
              <direction><sound tempo="96"/></direction>
              <note><pitch><step>E</step><octave>5</octave></pitch><duration>2</duration><voice>1</voice><type>half</type>
                <lyric number="1"><syllabic>single</syllabic><text>Praise</text></lyric>
                <lyric number="2"><syllabic>single</syllabic><text>Sing</text></lyric></note>
              <note><chord/><pitch><step>C</step><octave>5</octave></pitch><duration>2</duration><voice>1</voice><type>half</type></note>
              <note><pitch><step>F</step><alter>1</alter><octave>5</octave></pitch><duration>2</duration><voice>1</voice><type>half</type><accidental>sharp</accidental>
                <lyric number="1"><syllabic>single</syllabic><text>God</text></lyric>
                <lyric number="2"><syllabic>single</syllabic><text>now</text></lyric></note>
              <backup><duration>4</duration></backup>
              <note><rest/><duration>2</duration><voice>2</voice><type>half</type></note>
              <note><pitch><step>A</step><octave>4</octave></pitch><duration>2</duration><voice>2</voice><type>half</type></note>
            </measure>
            <measure number="2">
              <direction><direction-type><words>⌝</words></direction-type></direction>
              <note><pitch><step>G</step><octave>5</octave></pitch><duration>4</duration><voice>1</voice><type>whole</type>
                <lyric number="1"><syllabic>single</syllabic><text>high.</text></lyric>
                <lyric number="2"><syllabic>single</syllabic><text>loud.</text></lyric></note>
              <barline location="right"><bar-style>light-heavy</bar-style></barline>
            </measure>
          </part>
          <part id="P2">
            <measure number="1">
              <attributes><divisions>1</divisions><key><fifths>0</fifths></key><time><beats>4</beats><beat-type>4</beat-type></time><clef><sign>F</sign><line>4</line></clef></attributes>
              <note><pitch><step>G</step><octave>3</octave></pitch><duration>4</duration><voice>1</voice><type>whole</type></note>
              <note><chord/><pitch><step>C</step><octave>3</octave></pitch><duration>4</duration><voice>1</voice><type>whole</type></note>
            </measure>
            <measure number="2">
              <note><pitch><step>B</step><octave>3</octave></pitch><duration>4</duration><voice>1</voice><type>whole</type></note>
              <note><chord/><pitch><step>G</step><octave>2</octave></pitch><duration>4</duration><voice>1</voice><type>whole</type></note>
            </measure>
          </part>
        </score-partwise>
        """;
}
