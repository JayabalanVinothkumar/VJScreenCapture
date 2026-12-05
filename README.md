# VJ Screen Capture

Snagit-style screenshot tool for Windows (.NET 8 WinForms).

## Capture
- **PrtScn**: region capture (default). Drag to select, Esc cancels.
- Tray menu: *Capture Full Screen* (screen under the cursor), *Open Captures Folder*.
- Every capture is copied to the clipboard and saved automatically to `Captures\` next to the EXE.

## Editor
- Tools: Select/move, Crop, Rectangle, Ellipse, Line, Arrow, Pen, Highlight, Text, Step callouts (numbered), Blur, Pixelate.
- Color, line width, Fill toggle (for shapes and text).
- Image: Apply Crop (Enter), Rotate Left/Right, Flip H/V, Resize %, Add Border.
- Undo/Redo (Ctrl+Z / Ctrl+Y), Delete selected (Del), Zoom (Ctrl +/-, toolbar), Fit.
- Copy (Ctrl+C), Save (Ctrl+S, new file in Captures), Save As, Paste as new capture (Ctrl+V).
- Unsaved edits are stored automatically when the editor closes.

## Build
Requires the .NET 8 SDK on Windows.

    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true

Output: `bin\Release\net8.0-windows\win-x64\publish\VJScreenCapture.exe`

Note: on Windows 10/11, PrtScn may be bound to Snipping Tool ("Use the PrtScn button to open screen snipping"). Turn that off in Settings > Accessibility > Keyboard, or the hotkey will show a warning and the tray menu still works.
