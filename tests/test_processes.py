"""The island reads running programs straight from Windows. It must see what the PowerShell query sees."""
from __future__ import annotations

import os
import subprocess
import sys
import unittest

import activity
import engine


class ProcessTests(unittest.TestCase):
    def test_reads_the_exact_command_line(self) -> None:
        args = [sys.executable, "-c", "import sys; print(1, flush=True); sys.stdin.read()", "--user-data-dir=C:\\Été\\Mon compte"]
        with subprocess.Popen(args, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as child:
            child.stdout.readline()
            self.assertEqual(activity.command_line(child.pid), subprocess.list2cmdline(args))
            self.assertIn(child.pid, activity.processes())
            child.stdin.close()

    def test_a_closed_or_protected_process_is_skipped(self) -> None:
        self.assertIsNone(activity.command_line(0))

    def test_lists_only_the_requested_programs(self) -> None:
        name = activity.processes()[os.getpid()][1]
        rows = activity.details({name})
        self.assertIn(os.getpid(), [row[0] for row in rows])
        self.assertEqual({row[1] for row in rows}, {name})
        self.assertEqual(activity.details({"no-such-program.exe"}), [])

    def test_profiles_are_sorted_like_with_the_powershell_query(self) -> None:
        root = engine.PROJECT_DIR / engine.CLAUDE.profiles_dirname
        rows = lambda *apps: [(engine.CLAUDE, 7, "x", f'"claude.exe" "--user-data-dir={root / "Mon compte"}"')]
        self.assertEqual(engine.all_running_instances(rows)[engine.CLAUDE], ({"Mon compte": [7]}, []))


if __name__ == "__main__":
    unittest.main()
