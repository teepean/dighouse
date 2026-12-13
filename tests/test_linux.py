"""Linux: Dighouse's own folders follow the XDG rules, and the words and fonts suit a Linux computer."""

from pathlib import Path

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
    assert home in started.parents
    assert (Path.home() / "Dighouse").resolve() not in started.parents
