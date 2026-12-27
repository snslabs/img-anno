namespace ImgAnno.Tests;

[STATestClass]
public class EditorTests
{
    readonly AppDriver _app = new();

    [TestCleanup]
    public void Cleanup() => _app.Dispose();

    [TestMethod]
    public void PastedScreenshot_IsOpaqueAndExportsPixelExact()
    {
        var image = _app.PasteScreenshot();
        Assert.AreEqual(new Rect(0, 0, 640, 400), image.Box, "one image pixel is one canvas unit, whatever its DPI");
        CollectionAssert.AreEqual(Pictures.Pixels(Pictures.Screenshot()), Pictures.Pixels(Renderer.Render(_app.Elements)));
    }

    [TestMethod]
    public void SecondPaste_AddsAnotherElement()
    {
        _app.PasteScreenshot();
        _app.PasteScreenshot();
        Assert.HasCount(2, _app.Elements);
    }

    [TestMethod]
    public void OutputArea_GrowsWithContentOnEverySide()
    {
        _app.PasteScreenshot();
        _app.Draw(Tool.Line, 300, 200, 700, 200);
        _app.Draw(Tool.Line, 300, 200, -50, 200);
        var bounds = Renderer.OutputBounds(_app.Elements);
        Assert.AreEqual(new Rect(new Point(-52, 0), new Point(702, 400)), bounds);
    }

    [TestMethod]
    public void DrawnShape_IsSelectedAndReturnsToSelectTool()
    {
        _app.PasteScreenshot();
        var rect = _app.Draw(Tool.Rectangle, 100, 100, 250, 180);
        Assert.AreEqual(new Rect(100, 100, 150, 80), rect.Frame);
        Assert.AreEqual(Tool.Select, _app.View.Tool);
        Assert.AreSame(rect, _app.View.Selection.Single());
    }

    [TestMethod]
    public void Shift_ConstrainsShapesAndLines()
    {
        _app.PasteScreenshot();
        Assert.AreEqual(new Size(100, 100), _app.Draw(Tool.Ellipse, 300, 50, 400, 90, ModifierKeys.Shift).Frame.Size);
        Assert.AreEqual(350, ((LineElement)_app.Draw(Tool.Line, 50, 350, 300, 340, ModifierKeys.Shift)).End.Y, 0.001);
    }

    [TestMethod]
    public void Pen_StaysActive()
    {
        _app.PasteScreenshot();
        var stroke = (PenElement)_app.Draw(Tool.Pen, 100, 100, 150, 150);
        Assert.IsGreaterThan(2, stroke.Points.Length);
        Assert.AreEqual(Tool.Pen, _app.View.Tool);
    }

    [TestMethod]
    public void DragInsideSelectedOutline_MovesItAndNotTheScreenshot()
    {
        var image = _app.PasteScreenshot();
        var rect = _app.Draw(Tool.Rectangle, 100, 100, 250, 180);
        _app.Drag(175, 140, 195, 150);
        Assert.AreEqual(new Point(120, 110), rect.Frame.TopLeft);
        Assert.AreEqual(new Point(0, 0), image.Box.TopLeft);
    }

    [TestMethod]
    public void ImageCorner_KeepsProportions()
    {
        var image = _app.PasteScreenshot();
        _app.Drag(640, 400, 320, 200);
        Assert.AreEqual(new Rect(0, 0, 320, 200), image.Box);
    }

    [TestMethod]
    public void UndoRedo_AndDirtyState()
    {
        _app.PasteScreenshot();
        _app.View.Document.MarkSaved();
        _app.Draw(Tool.Rectangle, 100, 100, 250, 180);
        Assert.IsTrue(_app.View.Document.IsDirty);

        _app.View.Undo();
        Assert.HasCount(1, _app.Elements);
        Assert.IsFalse(_app.View.Document.IsDirty, "back at the saved state");

        _app.View.Redo();
        Assert.HasCount(2, _app.Elements);
    }

    [TestMethod]
    public void Escape_CancelsDrag()
    {
        _app.PasteScreenshot();
        _app.Down(60, 300);
        _app.Move(160, 350);
        _app.View.Escape();
        Assert.AreEqual(new Rect(0, 0, 640, 400), _app.Elements.Single().Frame);
    }

    [TestMethod]
    public void Text_IsNormalizedAndEmptyTextIsDiscarded()
    {
        _app.PasteScreenshot();
        _app.Type(100, 100, "one\r\ntwo\u0001");
        Assert.AreEqual("one\ntwo", ((TextElement)_app.Elements[^1]).Text);
        _app.Type(100, 300, "  ");
        Assert.HasCount(2, _app.Elements);
    }

    [TestMethod]
    public void CopiedElements_PasteAsEditableElements()
    {
        _app.PasteScreenshot();
        _app.Draw(Tool.Arrow, 100, 100, 250, 180);
        Assert.IsTrue(_app.Window.PasteData(MainWindow.MakeClipboardData(_app.Elements)));
        Assert.HasCount(4, _app.Elements);
        Assert.AreEqual(new Point(120, 120), ((LineElement)_app.Elements[^1]).Start);
    }
}
