import os
import subprocess
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"

HARNESS = r'''
using System;
using MultiClaude;
static class Harness
{
    static void Main()
    {
        Console.WriteLine(Hiders.Clean(@"C:\Games\Doom\DOOM.EXE"));
        Console.WriteLine(Hiders.Clean("  vlc "));
        Console.WriteLine(Hiders.Join(Hiders.Parse("vlc;VLC.exe; ;powerpnt")));
        Console.WriteLine(Hiders.Has("vlc;obs64", "OBS64.exe"));
        Console.WriteLine(Hiders.Has("vlc", "vlcx"));
        Console.WriteLine(Hiders.Has("", "vlc"));
        Console.WriteLine(Hiders.With("vlc", "Obs64.exe"));
        Console.WriteLine(Hiders.Without("vlc;obs64", "VLC.exe"));
        // Un écran de 1920 de large, puis un autre à gauche (coordonnées négatives).
        Console.WriteLine(Screens.Fit(960, 600, 0, 1920));
        Console.WriteLine(Screens.Fit(-960, 600, -1920, 0));
        Console.WriteLine(Screens.Fit(960, 3000, 0, 1920));
    }
}
'''


@unittest.skipUnless(CSC.exists(), "csc.exe de Windows introuvable")
class ScreensTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        folder = tempfile.TemporaryDirectory()
        cls.addClassCleanup(folder.cleanup)
        source = Path(folder.name) / "harness.cs"
        source.write_text(HARNESS, encoding="utf-8")
        wpf = CSC.parent / "WPF"
        references = [wpf / f"{name}.dll" for name in (
            "PresentationFramework", "PresentationCore", "WindowsBase", "UIAutomationProvider", "UIAutomationTypes")]
        references += [f"{name}.dll" for name in (
            "System.Drawing", "System.Xaml", "System.Web.Extensions", "System.Core", "Microsoft.CSharp")]
        exe = Path(folder.name) / "harness.exe"
        result = subprocess.run(
            [str(CSC), "/nologo", "/codepage:65001", "/target:exe", "/main:Harness", f"/out:{exe}",
             *[f"/r:{reference}" for reference in references], str(source), *map(str, sorted((ROOT / "app").glob("*.cs")))],
            capture_output=True, text=True, errors="replace", timeout=180)
        if result.returncode:
            raise AssertionError(result.stdout + result.stderr)
        cls.lines = subprocess.run([str(exe)], capture_output=True, encoding="utf-8-sig", check=True, timeout=30).stdout.split()

    def test_program_names_are_cleaned(self):
        self.assertEqual(self.lines[0:2], ["doom", "vlc"])
        self.assertEqual(self.lines[2], "vlc;powerpnt")

    def test_program_list_matches_whole_names_only(self):
        self.assertEqual(self.lines[3:6], ["True", "False", "False"])
        self.assertEqual(self.lines[6], "vlc;obs64")
        self.assertEqual(self.lines[7], "obs64")

    def test_island_stays_centred_and_inside_its_screen(self):
        self.assertEqual(self.lines[8], "660")
        self.assertEqual(self.lines[9], "-1260")
        self.assertEqual(self.lines[10], "0")


if __name__ == "__main__":
    unittest.main()
