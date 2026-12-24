# PawPrints

Create blueprint-style PNG drawings of your Kitten Space Agency craft inside the Vehicle Editor.

Arrange orthographic, projected, isometric and exploded views. Add part labels, flagnotes, dimensions, formatted text and performance blocks, then finish the sheet with a title, company logo and signoffs. Choose Blue, White, Cream or Charcoal paper with optional grids, zones and wear.

Part poses affect the drawing without changing your craft. Rendering runs locally; no Blender, AI service or companion application is required.

Open **Tutorials** in the drawing toolbar to browse the animated guides. Choose **?** beside a supported placement tool or icon shelf setting to open its lesson. The instructions stay visible beneath the animation. Choose **Replay** to watch the gesture again or **All tutorials** to browse the library.

## Get started

**PawPrints 0.6.8** requires **KSA 2026.12.16.6121** and **StarMap 0.5.4**. The package includes Windows x64 and Linux x86-64 libraries. Native Linux verification for this version is pending.

Install the complete release folder, including the Linux drawing library.

1. Install through Borea or download the mod ZIP from [Releases](https://github.com/DymndLab/PawPrints/releases) and follow the [installation instructions](INSTALL.md).
2. Load a craft in the Vehicle Editor, then choose **Editor > Open PawPrint Editor** or press **Ctrl+Alt+P**.
3. Choose an export folder, arrange your drawing and select **Export PNG**.

Use **Save Drawing** to keep an editable project for the current craft. Large craft and high-resolution sheets can use substantial memory. Compatibility with third-party parts varies with their implementation.

For problems, [open an issue](https://github.com/DymndLab/PawPrints/issues) with reproduction steps and your PawPrints, KSA and StarMap versions. See [security and local data](SECURITY.md) before sharing logs or files.

## New in 0.6.8

**Range to Ground** in Part Specs now follows KSA's **Antenna Power & Gain** setting. With it enabled, the drawing shows the longest two-way range on a band the antenna shares with the launch pad.

For KSA 6067, use [PawPrints 0.6.7](https://github.com/DymndLab/PawPrints/releases/tag/v0.6.7).

## New in 0.6.7

Right-click a gimballed engine and choose **Adjust Pose** to show its travel in a detail view. Use **Place > Part Specs** to illustrate parachutes, tanks and antennas. Combine a command pod's communications and tank ratings in one box, then drag either end of the leader to fine-tune its placement.

## New in 0.6.6

Magnify individual features with circular detail views, choose the front face of your craft visually, or lay out icon shelves for a desktop wallpaper. Open **Tutorials** for 17 animated guides. [Full release notes](distribution/RELEASE-NOTES.md)

## What’s new in 0.6.4

- Native Linux x86-64 and Windows x64 share one package. Keep the entire PawPrints folder together when installing manually.
- Failed captures now show a dismissible reason. For large craft, the message includes the budget and asks for the craft file and PawPrints log.

## What’s new in 0.6.3

- On first open each session, a short guide shows how to cancel, pan and zoom. Choose **Do not show again** to hide it, or turn it back on under **Preferences > Hotkeys**.
- For large craft, **Preferences > Remove mesh limit** lets capture continue past 100,000 mesh primitives. The checkbox defaults to off. Memory budgets apply in either mode.
- Diagnostic filenames now show the UTC day and time. Capture entries record the craft name, the active mesh limit and when capture continues beyond the default ceiling.

## What’s new in 0.6.2

- PawPrints closes when you leave the Vehicle Editor, so an unfinished New Drawing screen won’t carry over into the next editor session.
- Exploded views use the same parts-table letter as other views for the same part. Right-click a part label to switch between its table symbol and full text.
- Choose circular parts-table symbols or picket-shaped flagnote symbols in Preferences. Right-click an existing symbol to change its shape on the drawing.
- Remove individual marks under **Place → Placed wear**. **Ctrl+Z** restores the removed mark.

## What’s new in 0.6.1

- Arrange Views now has a visual grid picker. Drag from the X or click a cell to set your grid size.

## What’s new in 0.6.0

Start with a blank drawing, a template, or **Arrange views** to drag views into a snapping grid before editing. **Import Preferences** and **Export Preferences** transfer defaults and optional libraries between instances. Linked projections share a scale, and independent views can overlap. **Save Drawing** and **Open Drawing** keep editable projects in the active profile. **Export PNG** exports the finished image. Preferences offers a final PNG preview with its exact encoded size. Archival wear adds lettering rubs, paper tears and occasional coffee rings. Choose **Place > Place wear** to add an individual mark. [Release notes](distribution/RELEASE-NOTES.md)

## Contributing

For missing solar-cell detail, foil treatment or fallback labels on modded parts, see [Modded part support](docs/modded-part-support.md). The guide covers editing your installed rules and contributing support to PawPrints, using Tessera's solar panels as an example.

[DEVELOPMENT.md](DEVELOPMENT.md) covers building, tests, packaging and part-support definitions. The [architecture map](docs/architecture.md) explains the code.

| Directory | Contents |
| --- | --- |
| `src/` | Game integration, editor controls, rendering and storage |
| `tests/` | Automated checks, manual checklist and native game test drivers |
| `tools/` | Build, packaging, audit and capture tools |
| `assets/fonts/` | Initials fonts, licenses and provenance |
| `docs/` | Architecture, drawing layout and performance calculations |
| `distribution/` | Package metadata and release notes |

Project code is [MIT licensed](LICENSE). Fonts and dependencies retain their [own licenses](THIRD-PARTY-NOTICES.txt). Game assets and assemblies are loaded from your KSA installation and are not included in the mod.
