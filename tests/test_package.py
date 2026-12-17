import importlib.util
import os
import re
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest import mock
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("package", ROOT / "tools" / "package.py")
package = importlib.util.module_from_spec(spec)
spec.loader.exec_module(package)

CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET" / "Framework64" / "v4.0.30319" / "csc.exe"


class ZipTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = Path(folder.name)
        self.root = self.folder / "root"
        for name in package.FILES:
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(name, encoding="utf-8")
        self.embedded = self.folder / "embed.zip"
        with ZipFile(self.embedded, "w") as archive:
            for name in ("python.exe", "pythonw.exe", "python312.zip", package.PTH_NAME):
                archive.writestr(name, "original")

    def build(self, python):
        target = self.folder / "out.zip"
        package.write_zip(target, python, self.root)
        return ZipFile(target)

    def test_bundled_python_sits_next_to_the_exe_and_sees_the_modules(self):
        with self.build(self.embedded) as archive:
            names = set(archive.namelist())
            pth = archive.read(f"Multi-Claude/python/{package.PTH_NAME}").decode("ascii")
        expected = {f"Multi-Claude/{name}" for name in package.FILES}
        expected |= {f"Multi-Claude/python/{name}"
                     for name in ("python.exe", "pythonw.exe", "python312.zip", package.PTH_NAME)}
        self.assertEqual(names, expected)
        self.assertEqual(pth.splitlines(), ["python312.zip", ".", ".."])

    def test_the_exe_and_the_engine_have_the_same_version(self):
        version = re.search(r'^MANAGER_VERSION = "([^"]+)"', (ROOT / "engine.py").read_text("utf-8"), re.M)[1]
        source = (ROOT / "app" / "Version.cs").read_text("utf-8")
        self.assertEqual(re.findall(r'Version\("([^"]+)"\)', source), [version + ".0", version + ".0", version])

    def test_every_local_module_is_shipped(self):
        modules = {path.name for path in ROOT.glob("*.py")} | {path.name for path in ROOT.glob("*.pyw")}
        self.assertLessEqual(modules, set(package.FILES))

    def test_zip_without_python(self):
        with self.build(None) as archive:
            self.assertEqual(set(archive.namelist()), {f"Multi-Claude/{name}" for name in package.FILES})

    def test_archive_with_another_checksum_is_refused_without_downloading(self):
        (self.folder / package.PYTHON_ARCHIVE).write_bytes(b"altered")
        with mock.patch.object(package.urllib.request, "urlopen") as download:
            with self.assertRaises(SystemExit):
                package.fetch_python(self.folder)
        download.assert_not_called()

    def test_altered_download_is_never_cached_under_the_real_name(self):
        with mock.patch.object(package.urllib.request, "urlopen") as download:
            download.return_value.__enter__.return_value.read.return_value = b"altered"
            with self.assertRaises(SystemExit):
                package.fetch_python(self.folder)
        self.assertFalse((self.folder / package.PYTHON_ARCHIVE).exists())


# Appelle Engine.FindPython sans démarrer l'application : ni fenêtre, ni instance unique.
HARNESS = """
using System;
using System.Reflection;
static class Harness
{
    static void Main()
    {
        var method = typeof(Harness).Assembly.GetType("MultiClaude.Engine")
            .GetMethod("FindPython", BindingFlags.Static | BindingFlags.NonPublic);
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.Write(method.Invoke(null, null));
    }
}
"""


@unittest.skipUnless(CSC.exists(), "compilateur C# de Windows absent")
class FindPythonTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        folder = tempfile.TemporaryDirectory()
        cls.addClassCleanup(folder.cleanup)
        cls.folder = Path(folder.name)
        source = cls.folder / "harness.cs"
        source.write_text(HARNESS, encoding="utf-8")
        wpf = CSC.parent / "WPF"
        references = [wpf / f"{name}.dll" for name in (
            "PresentationFramework", "PresentationCore", "WindowsBase", "UIAutomationProvider", "UIAutomationTypes")]
        references += [f"{name}.dll" for name in (
            "System.Drawing", "System.Xaml", "System.Web.Extensions", "System.Core", "Microsoft.CSharp")]
        result = subprocess.run(
            [str(CSC), "/nologo", "/codepage:65001", "/target:exe", "/main:Harness",
             f"/out:{cls.folder / 'harness.exe'}", *[f"/r:{reference}" for reference in references],
             str(source), *map(str, sorted((ROOT / "app").glob("*.cs")))],
            capture_output=True, text=True, errors="replace", timeout=120)
        if result.returncode:
            raise AssertionError(result.stdout + result.stderr)
        cls.on_path = cls.folder / "installed"
        cls.on_path.mkdir()
        (cls.on_path / "python.exe").write_bytes(b"")

    def find(self):
        return subprocess.run([str(self.folder / "harness.exe")], env={**os.environ, "PATH": str(self.on_path)},
                              capture_output=True, encoding="utf-8-sig", check=True, timeout=30).stdout

    def assertSameFile(self, found, expected):
        self.assertTrue(os.path.samefile(found, expected), f"{found} != {expected}")

    def test_bundled_python_first_then_path(self):
        self.assertSameFile(self.find(), self.on_path / "python.exe")
        bundled = self.folder / "python" / "python.exe"
        bundled.parent.mkdir()
        bundled.write_bytes(b"")
        self.addCleanup(bundled.unlink)
        self.assertSameFile(self.find(), bundled)


if __name__ == "__main__":
    unittest.main()
