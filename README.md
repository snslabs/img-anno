# ImgAnno

A small Windows app for annotating screenshots, made for visualizing requirements on top of an image.
Paste a screenshot, draw on it, and save it as an editable SVG or a flat PNG/JPG.

- **Infinite canvas.** Images are ordinary elements, just like shapes and text: paste as many as you need, then move and resize them.
  The white page shows what will be exported and always fits the content.
- **Everything stays editable.** Lines, arrows, rectangles, ellipses, freehand strokes and text are kept as vector data.
- **Plain SVG files.** Images are embedded, so one file holds everything and opens in any browser.
- **One-key export.** `Ctrl+E` writes a PNG next to the SVG, under the same name.

## Build and run

Requires Windows and the [.NET SDK](https://dotnet.microsoft.com/download) 10 or later. There are no third-party runtime dependencies.

```
dotnet run
```

You can pass an SVG or image to open: `dotnet run -- picture.png`.

To create a single `publish\ImgAnno.exe` (it needs the .NET 10 Desktop Runtime):

```
dotnet publish ImgAnno.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o publish
```

## Shortcuts

| Keys | Action |
|---|---|
| `Ctrl+V` | Paste a screenshot, image files, text or copied elements |
| `Ctrl+C` / `Ctrl+X` | Copy / cut the selection; with nothing selected, `Ctrl+C` copies the whole picture |
| `Ctrl+S` / `Ctrl+Shift+S` | Save as SVG / save under a new name |
| `Ctrl+E` / `Ctrl+Shift+E` | Export to PNG / JPG |
| `Ctrl+N` / `Ctrl+O` | New / open an SVG or image |
| `Ctrl+Z` / `Ctrl+Y` | Undo / redo |
| `V` `L` `A` `R` `C` `P` `T` | Select, line, arrow, rectangle, ellipse, pen, text |
| `Shift` while drawing | Snap lines to 45°, draw squares and circles |
| `Shift` while resizing | Keep proportions of shapes; stretch images freely |
| `Shift`+click / `Ctrl+A` | Add to or remove from the selection / select all |
| Arrow keys / `Shift`+arrows | Move the selection by 1 / 10 pixels |
| `Shift+PgUp` / `Shift+PgDn` | Bring to front / send to back |
| `Delete` | Delete the selection |
| `Esc` | Finish text, cancel a drag, leave a tool, or clear the selection |
| `Ctrl`+wheel, `Ctrl+0`, `Ctrl+1` | Zoom, fit to window, 100% |
| Wheel / `Shift`+wheel | Scroll vertically / horizontally |
| Middle-drag or `Space`+drag | Pan |

Double-click a text to edit it. Dragging a corner of a text changes its font size.

## File names

The first save or export asks for a name. After that, `Ctrl+S` and `Ctrl+E` **overwrite** the files with that name without asking.

Opening a PNG or JPG starts a new document and suggests `<name>-annotated`, so the original is not replaced by accident.
SVG files from other programs can be opened, but only the basic elements are read. The app warns about this and asks for a new name when saving.

## Tests

```
dotnet test tests/ImgAnno.Tests
```

The tests drive the real window off-screen, so they need a Windows desktop session. They do not use your mouse or clipboard.

## Code overview

| File | Purpose |
|---|---|
| `Elements.cs` | The element types: drawing, hit testing, moving, resizing |
| `Document.cs` | The list of elements, undo/redo, unsaved state |
| `CanvasView.cs` | The canvas: mouse tools, selection, text editing, zoom |
| `MainWindow.xaml(.cs)` | Toolbar, shortcuts, files, clipboard |
| `SvgFile.cs` | Reading and writing SVG |
| `Renderer.cs` | Output area and PNG/JPG rendering |
| `ImageData.cs` | Decoding and embedding of pictures |

## License

[Apache License 2.0](LICENSE)
