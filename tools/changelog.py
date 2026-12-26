"""Writes the notes of a release from the titles of the commits since the release before.

    python tools/changelog.py 0.9.1 notes.md

A title says where and what: "Roads - Fix a junction without a crossing". Its first word sorts it. Merged pull requests come
the same way, with their number. Titles that start with Build, Docs, Tests or CI, merges, and commits with "[skip changelog]"
are left out. What docs/releases/<version>.md says stands above the list; the first release has only that.
"""
import re, subprocess, sys
from pathlib import Path

GROUPS = {
    "ADDED": ("add", "adds", "added", "new", "support"),
    "FIXED": ("fix", "fixes", "fixed", "correct", "repair"),
    "IMPROVED": ("improve", "improves", "improved", "faster", "speed", "optimise", "optimize", "tidy", "better"),
    "CHANGED": (),  # everything else
    "TRANSLATIONS": ("translate", "translation", "translations", "german", "english"),
}
OURS = ("build", "docs", "doc", "test", "tests", "ci", "readme", "release", "tools")
ROOT = Path(__file__).resolve().parent.parent


def git(*args):
    return subprocess.run(("git", *args), cwd=ROOT, capture_output=True, text=True, encoding="utf-8")


def tag_before(version):
    """The last release. A test version counts from the one before it, a full version from the last full one."""
    args = ["describe", "--tags", "--abbrev=0", "--match", "v[0-9]*"]
    if "-" not in version:
        args += ["--exclude", "*-*"]
    found = git(*args)
    return found.stdout.strip() if found.returncode == 0 else None


def sort(titles):
    """The titles by group, each group by the alphabet. None: not for the notes."""
    groups = {name: [] for name in GROUPS}
    for title in titles:
        title = title.strip()
        where, dash, what = title.partition(" - ")
        if not dash:
            what = title
        first = (re.match(r"[A-Za-z]+", what) or [""])[0].lower()
        area = (re.match(r"[A-Za-z]+", title) or [""])[0].lower()
        if not title or title.startswith("Merge ") or area in OURS:
            continue
        group = next((name for name, words in GROUPS.items() if first in words), "CHANGED")
        if dash and where.strip().lower() in GROUPS["TRANSLATIONS"]:
            group = "TRANSLATIONS"
        groups[group].append(title)
    return {name: sorted(set(lines), key=str.lower) for name, lines in groups.items() if lines}


def notes(version):
    parts = []
    intro = ROOT / "docs" / "releases" / f"{version}.md"
    if intro.exists():
        parts.append(intro.read_text(encoding="utf-8").strip())
    before = tag_before(version)
    if before:
        log = git("log", f"{before}..HEAD", "--no-merges", "--format=%s%x1f%b%x1e").stdout
        commits = [c.strip("\n").split("\x1f") for c in log.split("\x1e") if c.strip()]
        groups = sort(c[0] for c in commits if "[skip changelog]" not in "".join(c))
        if groups:
            parts.append("## Change log")
        for name, lines in groups.items():
            parts.append(f"**{name}:**\n\n" + "\n".join(f"- {line}" for line in lines))
    if not parts:
        sys.exit(f"Nothing to say about {version}: write docs/releases/{version}.md, or commit something since {before}.")
    return "\n\n".join(parts) + "\n"


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    text = notes(sys.argv[1])
    Path(sys.argv[2]).write_text(text, encoding="utf-8", newline="\n")
    sys.stdout.reconfigure(encoding="utf-8")
    print(text)
