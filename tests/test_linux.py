"""Linux: Dighouse's own folders follow the XDG rules, and the words and fonts suit a Linux computer."""

import os
import subprocess
import sys
from pathlib import Path

import pytest
from PIL import ImageFont

from dighouse import system


def test_linux_folders_follow_xdg(monkeypatch):
    monkeypatch.setattr(system, "WINDOWS", False)
    monkeypatch.setattr(system, "LINUX", True)
    monkeypatch.setenv("XDG_DATA_HOME", "/x/data")
    monkeypatch.setenv("XDG_CACHE_HOME", "/x/c")
    assert system.support_dir() == Path("/x/data/dighouse")
    assert system.cache_dir() == Path("/x/c/dighouse")
    monkeypatch.delenv("XDG_DATA_HOME")
    monkeypatch.delenv("XDG_CACHE_HOME")
    assert system.support_dir() == Path.home() / ".local" / "share" / "dighouse"
    assert system.cache_dir() == Path.home() / ".cache" / "dighouse"


def test_mac_folder_unchanged(monkeypatch):
    monkeypatch.setattr(system, "WINDOWS", False)
    monkeypatch.setattr(system, "LINUX", False)
    assert system.support_dir() == Path.home() / "Library" / "Application Support" / "Dighouse"


def test_linux_words(monkeypatch):
    monkeypatch.setattr(system, "LINUX", True)
    monkeypatch.setattr(system, "WINDOWS", False)
    assert system.computer() == "computer"
    assert system.terminal() == "terminal"


def test_font_found_on_this_machine():
    if any(Path(f).exists() for f in system.FONTS):
        assert isinstance(system.font(12), ImageFont.FreeTypeFont)


def test_tests_never_make_projects_in_the_persons_folder(tmp_path):
    """Projects asked for in /tmp go to the projects folder (project.lasting_folder), and on Linux the test folders are in
    /tmp: so the tests keep a projects folder of their own, and a blind test started here never lands in ~/Dighouse."""
    from dighouse import answers, project
    home = project.projects_home().resolve()
    assert home != (Path.home() / "Dighouse").resolve()
    started = Path(answers.start(tmp_path, "cahokia")["project"]).resolve()
    assert (Path.home() / "Dighouse").resolve() not in started.parents
    # Where the test folder counts as temporary (always on Linux) the project went to the tests' own projects folder;
    # elsewhere it stayed in the test folder.
    assert home in started.parents or tmp_path.resolve() in started.parents


@pytest.mark.skipif(not sys.platform.startswith("linux"), reason="the Linux install script")
def test_install_says_why_the_build_failed(tmp_path):
    """dotnet prints its build errors on standard output: a failed build shows them, not only 'Building…'."""
    fake = tmp_path / "bin"
    fake.mkdir()
    (fake / "dotnet").write_text("#!/bin/sh\necho 'Views/X.cs(3,1): error CS1002: ; expected'\nexit 1\n")
    (fake / "dotnet").chmod(0o755)
    script = Path(__file__).parents[1] / "linux" / "scripts" / "install.sh"
    env = {**os.environ, "PATH": f"{fake}:{os.environ['PATH']}", "PREFIX": str(tmp_path / "prefix")}
    run = subprocess.run(["sh", str(script)], env=env, capture_output=True, text=True)
    assert run.returncode != 0
    assert "error CS1002" in run.stdout + run.stderr
    assert not (tmp_path / "prefix" / "share" / "dighouse-app").exists()
