using Hymns.Core.Music;
using Hymns.Core.Services;
using Xunit;

namespace Hymns.Tests;

public class AudioExportTests
{
    static string Bank
    {
        get
        {
            var dir = new DirectoryInfo(TestData.SeedFolder).Parent!;
            return Path.Combine(dir.FullName, "Sounds", "GeneralUser-GS.sf2");
        }
    }

    [Fact]
    public async Task RendersTheFullHymnToWav()
    {
        var info = ScoreAnalyzer.Analyze(MusicXml.Parse(TestData.SeedXml("hymns", "the-morning-breaks")));
        var score = PlaybackScore.From(info);
        string path = Path.Combine(Path.GetTempPath(), "hymns-test-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            double last = 0;
            await AudioExport.RenderWavAsync(Bank, score,
                new AudioExport.Options(Instruments.GetEnsemble("organ").Programs, 80, 2.0, 0, 0, PlayFrom.FullHymn, [0, 1]),
                path, new Progress<double>(p => last = p));
            var bytes = await File.ReadAllBytesAsync(path);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
            Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(bytes, 8, 4));
            int dataBytes = BitConverter.ToInt32(bytes, 40);
            Assert.Equal(bytes.Length - 44, dataBytes);
            double seconds = dataBytes / 4.0 / 44100;
            // Introduction + 2 verses of 24 measures of 3/4 at double speed (≈200 bpm), plus the ending.
            double expected = (info.Introduction.Sum(s => s.End - s.Start) + 2 * info.Length) * 60 / (info.Bpm * 2);
            Assert.InRange(seconds, expected, expected + 8);
            // There is sound: some samples are far from silence.
            int loud = 0;
            for (int i = 44; i + 1 < bytes.Length; i += 2) if (Math.Abs(BitConverter.ToInt16(bytes, i)) > 3000) loud++;
            Assert.True(loud > 10000, $"only {loud} loud samples");
        }
        finally { File.Delete(path); }
    }
}
