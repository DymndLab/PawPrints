# PawPrints roadmap

The 0.6 candidate implements shared geometry, bounded station rendering, automatic craft refresh and editable projects. The [candidate release notes](../distribution/RELEASE-NOTES.md) describe the current workflow.

## Large stations and complex craft

The shared candidate exported a 1,729-part station with 3.84 million captured triangles in 4K Normal and Detailed on Windows. Remaining performance work is to measure interactive capture on other large craft and editing responsiveness with several large views on one sheet.

## Craft updates and drawing recovery

The 0.6.6-local.1 preview offers an explicit match against an edited vehicle. It checks saved part addresses, attachment cuts and engine references before replacing the current drawing. A referenced part must have a unique address on both vehicles. Earlier files can acquire that evidence by opening and saving them with their original vehicle.

## Naming editable drawings

In 0.6.6-local.1, the first **Save Drawing** suggests the drawing title. Later saves update the named file. **Save As** creates a separate copy and **Open Drawing** lists both filenames.

## Layout and placement

- The preview explains in **Place** when sheet settings need to be generated. **Layout > Select Front Face** opens a fixed isometric craft preview. Hovering highlights the nearest face by its projected center, and clicking makes that side the front for the main views and their linked projections. **Cancel** keeps the current front.
- Newly saved custom templates retain their proportions when fitted to a different sheet shape. Confirm the result with a desktop-to-square layout in game.
- The local.36 preview includes a draggable layout in Select Views. Check the group move, unlink prompt and saved arrangement in game.
- Check whether changing initials size shifts the writing to the right in the title block.

## Tutorial access

- **Approved design: split button (mockup 06).** The main segment activates the tool. A narrow **?** segment shares its background and outer border, with a thin divider between the two click targets. Selecting **?** opens that tool’s lesson directly.
- Detail, Desktop Icon Shelf and its seven grid settings use the split control. Extend it to the remaining tools when their lessons ship.
- Rework **All tutorials** so players can find a lesson when they don’t know which tool to start with. Mock up browsing layouts for review before choosing one.

## Part Specs

Expand the existing engine workflow so players can select an individual part and place its specifications on the drawing. Use the values KSA exposes for that particular part.

| Part type | Planned specifications |
| --- | --- |
| Fuel tanks | Implemented in the 6067 preview. The selected part shows storage volume and loaded mass and capacity by substance. |
| Parachutes | Implemented in the 6067 preview. The block reads the fitted canopy count, configured deployment and reefing values, and per-canopy drag area and load ratings. |
| Heat shields | Pending a thermal protection rating. The 6067 stock heat-shield definitions expose structure and attachment dimensions. |
| Antennas | Implemented in the 6067 preview, including antennas on pods and probe cores. Ground range and relay draw follow the active comms rules. |

The approved parachute placement design offers **Staggered** (default) and **Crown**, with a live preview and a narrower box for a single displayed chute group. Both arrangements use inward-tilted canopy vectors. The four-canopy Crown draws two overlapping pairs, with the right pair slightly lower. The 0.6.7-local.5 preview includes this layout in the placement dialog and printed chute block.

### Communications device roles

The Signal, Relay and Ground connect illustrations describe the purpose the player wants to show on a drawing.

When KSA or a mod introduces dedicated communications devices, inspect their definitions for reliable role information. Candidate labels include **Integrated communications** for a capsule or probe core, **Relay** for a dedicated relay and **Direct** for a dedicated direct-link antenna. Identical ratings can serve different purposes. Keep **Communications** as the fallback and extend the roles as real parts establish them.

Once those definitions are verified, add antenna statistics and role guidance to the [modded part support guide](modded-part-support.md). Cover range power, relay draw, their units and how game rules affect calculated range to ground.

## Drawing text size

### Flagnotes and text editing

- The preview preserves long flagnotes through editing and table wrapping. Existing project-size and printable-area budgets apply.
- The formatted text editor hides the underlying native input caret. Confirm the visible caret follows the next insertion point in game.

### Layout text

**Layout > Drawing text size** shows pixel heights on the sheet for part labels, view captions and the main title. Scale lines and secondary title-block fields keep their proportions. **Title Block > Signoffs** also accepts pixel heights for initials.

Use the square Gemini 7 cargo-bay drawing as a readability check. At full-sheet size, the part names, exploded-view caption and company name should be easy to read in both the preview and the exported PNG. Check that larger text fits its boxes and that leaders still meet their labels after resizing.

## Dimensions

Simplify placement to selecting a view and clicking to place the preview. Improve hover and selection legibility and use clearer Delete labels. Add custom dimensions between two selected points as a later extension.

## Tolerances

Add tolerances to individual dimensions and a configurable **General Tolerances** area in the title block. Explore symmetric plus/minus, unequal upper/lower deviations and limit dimensions, with explicit units and precision. Individual tolerances override general values. Formats and defaults need design review. Future work outside the current workflow refactor.

## Circular detail views

- **Test saving a template with a detail view.** Today templates omit circular details. The preferred behavior to try is to prompt for a new source view when applying the template, then let the player mark the feature to magnify. Test on the original craft and a different craft, including skipping the prompt. Check that the parent view survives and that no orphaned circle, letter or inset appears.
- In 0.6.6-local.1, choose **Place > Detail**, drag from a feature to set the source circle, then click to place its magnified view. The parent circle carries the matching letter. The inset renders from craft geometry, starts at twice the parent scale and has its own scale control. Editable drawings retain the feature binding.
- Drag the letter beside the source circle to move the area being magnified. Drag anywhere on the source rim to change its radius. Release to apply or right-click to cancel. Drag the inset caption to move the magnified view on the sheet.
- In 0.6.6-local.3 the detail boundary has a narrow knockout. Paper and grid show through on both sides of the line during placement, resizing and in the finished print.
- The source letter follows **View captions** by default. Right-click the letter or the inset caption to set its size in sheet pixels. **Use layout size** restores the default for that label.
- Right-click the magnified view or its caption and choose **Remove border** to hide its outer ring. **Re-apply border** restores it. The source circle still identifies the magnified area.
- Existing exploded views use the heading **Exploded Detail A**, retaining their assigned letter and custom caption. The preview uses the existing four-detail budget for exploded and magnified views together.

## Sectional and cutaway views

Explore a user-defined cutting plane for revealing internal craft structure, enclosed engines and other components. Let the player position and rotate the plane, including angled cuts, choose which side remains visible, and preview the result in the drawing. The cut affects only that view and leaves the craft intact. This covers internal craft geometry; IVA cabin rendering is a separate question. Validate geometry availability, section linework and memory/performance costs before committing to implementation. Future work, outside the current workflow refactor scope.

## Print colors and additional themes

- Compare two versions of the same white sheet: the current charcoal ink with blue placement previews, and blue ink with black placement previews. Check fine panel lines, small labels and the grid at normal zoom and in the exported PNG.
- Use that comparison to decide whether to offer more built-in themes, let players choose their own paper and ink colors, or support both. For custom colors, explore choosing a contrasting placement color automatically so players can pick the look of their print without also having to tune the editor.

## Paper wear patterns

The 0.6.0-local.35 preview applies a lettering rub at every wear level above Off. The count rises from one light scuff at level 1 to three or four stronger rubs at level 5. Tears vary in shape, edge, depth and reflection. Solid fibers cover the underlying print on all four themes.

| Level | Rubs | Any tear | Two tears | Coffee ring |
| --- | --- | --- | --- | --- |
| Off | 0 | 0% | 0% | 0% |
| 1 | 1 | 5% | 0% | 0% |
| 2 | 1 or 2 | 15% | 5% | 5% |
| 3 | 2 | 40% | 10% | 8% |
| 4 | 2 or 3 | 65% | 25% | 15% |
| 5 | 3 or 4 | 100% | 40% | 20% |

The two-tear percentage is included in the any-tear percentage. **Place > Place wear** offers thumbnails for four tears, four rubs and a coffee ring. Adjust the size and angle and click repeatedly to place marks. Edge snapping is optional for tears. Placed marks work with automatic wear Off and persist in the editable drawing. In-game placement testing is pending.

## Linework refinement

A trial filter for isolated specks changed 19 pixels on one captured landing leg and none on a second. Both kept the same silhouettes. Further work needs a drawing where the specks are easier to see.

Explore line-weight preferences for the drawing and its PNG export. Compare the standard weight with a fine stroke at smaller export dimensions and judge legibility at the final pixel size. Explore independent line thickness for part outlines and internal details. Small parts should retain their outline weight while their internal seams can print thinner.

### Part labels near other views

Explore wrapping a long part label when its single-line text would run into a neighboring view. Keep the leader attached to the same part and the text close to the chosen position. Test near sheet edges and between closely spaced views, including what to do when even a wrapped label cannot fit.

### Drawings of unsaved vehicles

Test drawing and reopening both a never-saved vehicle and a saved vehicle edited since its last save. Check what survives closing the editor and restarting KSA, and whether the existing vehicle file reproduces the craft exactly as drawn. If recovery needs more than the drawing stores, evaluate caching the matching vehicle snapshot or offering an automatic vehicle save when no matching file exists. Preserve existing vehicle saves.

### Drawing font sizes

Rework font resizing so part labels are readable on 4K drawings. Compare the same labeled craft at 1080p and 4K, both at full size and scaled to fit the screen. Explore defaults that scale with drawing resolution while preserving explicit font sizes in saved drawings.

## Native Linux support

The shared 0.6.0-local.36 preview targets Windows x64 and native Linux x86-64 on KSA 5949 with StarMap 0.5.4. Community testing on native Linux is pending. Test the same ZIP used on Windows and report startup, font and logo rendering, folder selection, editable save/reopen and PNG export.

## Animated tutorials

- **Deferred — first-angle and third-angle projection tutorials.** Keep the existing lander drafts. Once the author supplies the clip or screenshots, review how the example explains where each view lands, then storyboard the two lander lessons. [Author’s video reference](https://www.youtube.com/watch?v=Gbj7CfoA_sk)

For a multi-page instruction box, show one hollow yellow dot per page. Fill each dot when the first character of its page appears and keep earlier dots filled as the lesson advances.

Open **Tutorials** from the drawing toolbar or use **?** beside the corresponding control. Numbered steps stay visible while the animation loops. Center the title. Fit the drawing and its captions to the available viewport across the full gesture, including the final scale. Reserve left-side space only while an actual panel control needs it. Float a tool on the left when it belongs to the left panel. Open a context menu beside the caption or part that was right-clicked, keep it inside the viewport, and dismiss it when a command is chosen. Show subsequent dialogs in their own window. When one selection opens the next control, keep the first selection visible and show a down arrow before the cursor makes the next click. Keep canvas gestures on their actual drawing targets.

Click-driven guides use **Mouse over point**. Its raised white tip marks the click location. The pressed button lights orange on the left or bright mint on the right, including throughout a drag. The footer shows keycaps and gestures on the left and the mouse click on the right.

| Status | Lesson | What the player sees |
| --- | --- | --- |
| In local preview | Place and edit a detail view | Circle the landing foot, place the magnification, drag A up to the RCS and widen the source circle. |
| In local preview | Shelf placement grid · Preview icon size · Column and row spacing · Left and top offset | Four guides cover the shelf controls where each is used. |
| Review | Place a secondary view | Right-click FRONT, project to the right and place, then repeat from FRONT to place TOP. |
| Review | Move and scale a detail view | Move the inset by its caption and enlarge it while the source circle stays put. |
| Planned | Place a desktop icon shelf | Show how to choose a shelf and drag out its footprint before adding help to the Desktop Icon Shelf placement button. |
| On hold | Select Front Face | Rework how the craft and highlighted face relate before showing the resulting front view. |
| Review | Place a primary view | Start with an empty sheet, position the craft and confirm placement. |
| Review | Scale orthographic and isometric views | Keep FRONT, RIGHT SIDE, TOP and a standalone ISOMETRIC visible. Use **Adjust Scale** on FRONT and show all three linked orthographic views resizing together. Then scale ISOMETRIC and show it resizing alone. Caption the result: “Isometric, three-quarter and other standalone views each have their own scale.” Keep unlinked orthographic views outside this lesson. |
| Review | Place a part label and move its leader | Pick a visible part. Drag the text and then each of the two leader handles to show what each controls. |
| Review | Place a flagnote | Attach a flag to a feature and show the corresponding entry in the flagnote table. |
| Review | Place a craft height dimension | Place the height beside a front or side view, then drag the bracket across the view while its ticks stay aligned to the craft. |
| Review | Place a kitten for scale | Show FRONT and a larger-scale ISOMETRIC side by side. Choose **Kitten for Scale → Place in view** and place a kitten in FRONT. Repeat for ISOMETRIC with the first kitten still visible so players can see how each kitten matches its view's scale and orientation. End with “Banana for Scale uses the same steps.” |
| Review | Build an exploded view | Place the view and move one part along an axis to expose the assembly. |
| Review | Arrange views on a grid | Place views into cells and show what an empty cell reserves. Pause over bright and dim cells while dragging a secondary view to show which destinations preserve its projection link. |
| Review | Pose a part for the drawing | Show the same animated part in two views. Deploy it with **This view only**, then choose **All views** and show the change in both. |
| Review | Adjust spacing in a projection group | Drag a group corner to change view size and spacing together. Alt-drag changes spacing. Shift-drag changes size. Outlines preview each operation until release. |
| On hold | Separate components inside an exploded view | The active exploded-view editor exposes branch selection. Revisit when component expansion is reachable from the drawing. |

Check tutorial legibility at smaller game-window sizes and test playback on native Linux.

## Unified editor UI

Start with a master inventory of right-click menus. Record each canvas target, how the menu opens, every command and submenu, the existing wording and order, availability conditions, and the action actually performed. Include printed SCALE, projections, exploded views, captions, part labels, references and icon shelves. Cross-check against the Place and Layout panels for actions players can currently reach only there.

Group equivalent actions across objects, then agree on shared names, ordering and behavior. For **Resize text**, map where it applies to view captions, part labels, free text, table lettering, shelf titles and title-block fields. Distinguish resizing a text box from resizing its lettering, and identify which targets still need implementation. Pilot the common commands on two different object types and test selection, undo, keyboard access and discoverability before applying them throughout the editor.

## Feedback

Please include the PawPrints footer version, KSA version, reproduction steps, and whether the issue affects the preview, exported PNG, or both. Review logs and craft files for private information before sharing them. Roadmap items describe intended improvements, not features already available in the current release.
