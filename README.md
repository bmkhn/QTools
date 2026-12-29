# QTools for AutoCAD

**Survey mapping tools for AutoCAD.**

Build a vicinity map from a reusable DWG template, edit project details, and frame a linked photo directly in the drawing. When you need to share boundaries, export selected polylines to Google Earth as a KMZ without saving an intermediate DWG.

## Commands

| Command | What it does |
| --- | --- |
| `QVICINITY` | Preview, place and uniformly scale a vicinity map |
| `QVEDIT` | Edit the project type, corporation and location |
| `QVIMAGE` | Attach or replace a linked image |
| `QVPAN` | Adjust the image inside its frame |
| `QKMZ` | Export selected WGS 84 / UTM Zone 50N polylines to KMZ |
| `QPLANLIST` | Review GE-Survey plans and copy or export their details |

## Install QTools on Windows

The included `QTools.dll` targets 64-bit AutoCAD for Windows with the 24.x managed API and .NET Framework 4.8. Releases that use modern .NET require a separate build. See the [Autodesk compatibility table](https://help.autodesk.com/cloudhelp/2025/ENU/AutoCAD-Customization/files/GUID-A6C680F2-DE2E-418A-A182-E4884073338A.htm). Keep the DLL and template filenames unchanged.

Download the repository using **Code → Download ZIP** and extract it. Copy [QTools.dll](QTools.dll) and [VicinityTemplate.dwg](VicinityTemplate.dwg) into the same folder, such as `C:\CAD\QTools`. Use the files at the repository root.

**Automatic startup requires a loader.** The AutoLISP startup file is separate from the DLL and isn't included in this repository. If you use an existing loader such as `GE-LoadAddons.lsp`, point its NETLOAD call to `QTools/QTools.dll` under your add-ons folder. Remove any old DLL load entry and restart AutoCAD. Otherwise follow this example.

1. Save the code below as `Load-QTools.lsp` in the installation folder. Change the DLL path to match your installation. Keep the forward slashes.
2. In AutoCAD, add the installation folder to **OPTIONS → Files → Trusted Locations** after reviewing the files.
3. Run `APPLOAD`, open **Startup Suite → Contents → Add**, and select the **.lsp** file. Restart AutoCAD and run `QVICINITY`.

```lisp
(setq qtools-dll "C:/CAD/QTools/QTools.dll")
(if (not (getcname "_QVICINITY"))
  (if (findfile qtools-dll)
    (command-s "_.NETLOAD" qtools-dll)
    (princ (strcat "\nCannot find " qtools-dll))))
(princ)
```

For a single session, run `NETLOAD` and select the DLL directly.

## List GE-Survey plans

Run `QPLANLIST` in the drawing. No selection is needed. The read-only window lists the lot or plan subject, owner or claimant, barangay, municipality or city, province, island and printed area. Plans from model space and paper layouts are sorted by barangay A–Z, then by ascending lot number within each barangay (Lot 2, Lot 2-A, Lot 10). Blank barangays sort last, and unnumbered subjects follow numbered lots within their group. The clipboard and CSV use the same order.

- **Copy to Clipboard** copies the entire report as tab-separated text for pasting into a spreadsheet.
- **Export CSV** saves a UTF-8 file with headers, review notes and a total.
- Amber cells indicate missing or unrecognized values. Check the plan count and names before using the report. A subject may include a lot description and a claimant may differ from the registered owner.

The total uses positive numeric areas in square metres, with explicit hectare values converted to square metres. Unreadable areas are excluded. The command reads printed values without measuring geometry or removing duplicate sheets.

QPLANLIST reads top-level attributed blocks and standard exploded GE-Survey title panels. Exploded panels need readable TEXT or MTEXT in the original arrangement, including **CONTAINING AN AREA OF** and a nearby island or province heading. It uses **AS SURVEYED FOR** or **AS PREPARED FOR** to locate the subject and name. Missing headings, moved fields, nested blocks, external references or text converted to linework can cause missing or incorrect results. If an explosion discarded the original values, use a drawing that still contains them.

## Create your first map

1. In plan view, choose a visible, unlocked layer. Run `QVICINITY` and click the lower-left corner. The distance to your second click sets the width in drawing units.
2. Choose **S** for Sustainable Forest Land Management Agreement (SFLMA), **A** for Proposed Alienable and Disposable Area (A&D), or **C** for custom text.
3. Enter the corporation, barangay and municipality. For example, entering `San Jose` and `San Luis` produces **Barangay San Jose** and **Municipality of San Luis**.
4. Double-click the empty map and select a JPG, PNG or BMP. The image fills the opening without stretching. Drag to pan and scroll to zoom. Press **Enter** to apply, **Esc** to cancel, or **R** followed by **Enter** to reset.

Double-click the **photo** to reframe it or the **border** to edit attributes. You can also use `EATTEDIT`. Save changes before switching to the native editor, which discards unsaved picker edits.

> **Sharing a drawing?** The photo is an external reference. Send it with the DWG or share a plotted PDF.

Insert each map independently. The raster and block are separate objects, so avoid copying them together or moving them separately. Zoom in to pan beyond the initial crop.


## Export boundaries with QKMZ

The same DLL also registers QKMZ. It reads selected polyline geometry directly from the current drawing. No conversion to DWG 2007, drawing save, Global Mapper installation or internet access is required.

1. Check that the actual WCS coordinates are WGS84 UTM Zone 50 North (EPSG 32650), in metres. X is easting and Y is northing. This is the zone centered on 117 degrees east. Local coordinates, paper-space outlines, other zones, other datums and millimetres will give wrong results. The command rejects grossly invalid coordinates but cannot identify the correct projection from numbers alone.
2. Select the desired polylines and run QKMZ, or run QKMZ first and finish the selection with Enter. Preselection requires PICKFIRST set to 1.
3. Choose the output KMZ filename. With FILEDIA set to 0, type the full path. Confirm before replacing an existing file.
4. Check the result against a known point in Google Earth before relying on it.

Each closed simple boundary exports as a separate outlined polygon. Open paths export as lines. The command uses world XY and ignores elevation. Arc segments are approximated with straight chords. Nested rings are separate features, not holes. QKMZ only reads directly selected polyline entities. It does not export map blocks, hatches or labels. The KMZ uses simple styling and layer/handle names. It does not reproduce Global Mapper styling or metadata.

## Template preparation

Save the design in model space as VicinityTemplate.dwg in a DWG format your AutoCAD installation can open. Keep the outer border at the limits of the artwork. Remove stray objects outside it since the overall extents determine width and anchor. The template's drawing origin can be remote.

Keep the empty map area, title, legend, compass, border and fixed scale bar as drawn. The command scales everything together without recalibrating the bar. Keep the required fonts installed. AutoCAD can reuse existing layers, text styles and nested blocks of the same name in the destination. Check for conflicting definitions if appearance differs.

V2 uses four centered, multiline, nonconstant ATTDEF objects in model space. Preserve their tags, styles and alignment points when revising the artwork. The template shows the tags when opened directly. The inserted block shows the following defaults.

| Template text | Attribute tag |
| --- | --- |
| {{CORPORATION NAME}} | CORPORATION_NAME |
| Barangay {{Barangay Name}} | BARANGAY |
| Municipality of {{Municipality Name}} | MUNICIPALITY |
| {{PROJECT TYPE}} | PROJECT_TYPE |

## Automatic fitting

QVICINITY measures each entry using its AutoCAD font, wraps the text and reduces its height only as needed. The width and height limits follow the 263-unit V2 layout at any insertion size. Extremely long values can become small. Review the plot before printing. If you change the layout, update the field limits in FitField and rebuild.

The loaded plugin refits the four multiline QVICINITY attributes after EATTEDIT, ATTEDIT or -ATTEDIT finishes. Close the editor to see the result. Shortening text lets it grow back up to its original design size. Older single-line maps retain their original behavior. For predictable results, enter plain text without font or height overrides.


## AutoCAD testing checklist

- Check that the full preview follows the cursor before both clicks. Compare the border, compass, fonts, colors, hatches, legend, title and scale bar against the source.
- Place two maps at different sizes with different text. Confirm one block per map, uniform scale and an empty image area. Edit one with EATTEDIT and verify the other stays unchanged.
- Press Esc separately during placement, sizing and attribute entry. Verify no partial map remains. Insert a new map and undo it with U.
- Save and reopen the drawing. Check that attributes remain editable.
- In a separate installation copy, omit the DWG. Confirm QVICINITY reports the missing path and adds nothing.

## Optional rebuild

The DLL is already built. To rebuild, close any AutoCAD session using it and run `.\build.ps1` from PowerShell in this folder. The script detects a standard AutoCAD 24.x installation. For custom or multiple installations, pass `-AutoCAD 'C:\path\to\AutoCAD'` to select the folder containing `acmgd.dll`. The script uses the Windows .NET Framework C# compiler and the installed AutoCAD managed assemblies. No downloads are needed.
