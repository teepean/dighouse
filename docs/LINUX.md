# Dighouse on Linux

There is no Linux app. The archaeology tools, which do the searching, checking and record keeping, run on Linux, and
Claude Code drives them. You make your decisions in the chat and in each project's Markdown records instead of the app's
Decide screen.

## Set it up

You need [uv](https://docs.astral.sh/uv/) and [Claude Code](https://docs.claude.com/en/docs/claude-code/setup).

~~~sh
git clone https://github.com/chrissotraidis/dighouse.git
cd dighouse
./scripts/setup-linux.sh
~~~

The script installs the tools' Python packages and registers the tool server with Claude Code for your user
(`claude mcp list` shows it as `dighouse`). It also links the Dighouse skill into `~/.claude/skills`, which tells
Claude Code how to run a search. You can run it again at any time. To remove the tools: `claude mcp remove dighouse -s user`
and `rm ~/.claude/skills/dighouse`.

## A first search

~~~sh
mkdir -p ~/Dighouse && cd ~/Dighouse && claude
~~~

Then ask, for example: *"Use the dighouse skill. Run a blind test on a known site."*, or *"Make a project for the area
around a place and look at the ground there."* The agent fetches the ground, looks at the tiles, marks finds, slices and
checks them, and writes everything to the project's folder.

**Where things go.** Projects go in `~/Dighouse`, one folder each. A project folder can't be in `/tmp`, because the system
empties it. Downloads are cached in `${XDG_CACHE_HOME:-~/.cache}/dighouse` and the tools' own files are in
`${XDG_DATA_HOME:-~/.local/share}/dighouse`. Locations stay under each project's `private/` folder, as on a Mac.

**What you don't get without the app.** You won't have the Home and Decide screens, the live map, Turn it in 3D, Compare
two flights as a picture, the second opinion that the app asks for by itself, or one-press updates. In Claude Code you
decide each find by asking the agent to record your decision and reason. The records are the same Markdown either way,
so the app on a Mac or PC can open a project made on Linux.

## Finland

Dighouse reads Finland with no account or key:

| What | Dataset id | Where it comes from |
|---|---|---|
| The ground model, 2 m | `fi:mml-dem-2m` | The National Land Survey's (MML) elevation model, one 6 km sheet per file, on the Kapsi mirror |
| Raw laser points, newest flight | `fi:mml-laser` | MML's laser sheets (3 km) on the Kapsi mirror, the newest flight of each sheet |
| Raw laser points, one year | `fi:mml-laser:<year>` | The same, from one year's flight, where a sheet was flown more than once |
| The site register | (used by the checks) | Museovirasto's Muinaisjäännösrekisteri, ancient monuments and other heritage sites, points and areas |

All of it is CC BY 4.0. Things to know:

- **The open points are thin.** MML's open laser data is thinned to about 0.5 points per square metre, with about 0.4 of
  them on the ground. Each fetch reports the measured density. Below one ground return per square metre, it says the
  smallest feature the ground can show, about 3 m at 0.4. Single graves and other small features are not resolved. MML
  sells 5 points per square metre through its file service. A ground model you buy can be added with `import_terrain`.
- **The laser index.** Dighouse ships a list of which sheets were flown when (from a crawl of Kapsi in November 2026). New
  flights are published every year. To update the list: `uv run python scripts/fi_laser_index.py`.
- **The register's server sends sites from outside the box you ask about.** Dighouse keeps only those inside it.
- **Åland is not in Museovirasto's register.** It keeps its own register and has its own authority (Ålands
  landskapsregering). Dighouse reads Åland's lidar, but says the official record there isn't open to it.
- **Who to tell** about a find worth reporting: the regional responsible museum for archaeology (alueellinen vastuumuseo;
  in Varsinais-Suomi, the Turku Museum Centre) or Museovirasto.
- **Blind test.** `fi-paltta` is a cairn field in Salo. The register lists eight Bronze and Iron Age burial cairns there one
  by one. It is the calibration site for every Finnish dataset.
