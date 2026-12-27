namespace ImgAnno.Tests;

[STATestClass]
public class FileTests
{
    readonly AppDriver _app = new();
    readonly string _folder = Directory.CreateTempSubdirectory("ImgAnnoTests").FullName;

    string PathOf(string name) => Path.Combine(_folder, name);

    [TestCleanup]
    public void Cleanup()
    {
        _app.Dispose();
        Directory.Delete(_folder, true);
    }

    [TestMethod]
    public void SaveAndExport_OverwriteFilesWithTheSameName()
    {
        foreach (var name in new[] { "a.svg", "a.png", "a.jpg" }) File.WriteAllText(PathOf(name), "old");
        _app.PasteScreenshot();
        _app.View.Document.SvgPath = PathOf("a.svg");

        _app.Window.HandleKey(Key.E, ModifierKeys.Control);
        Assert.IsTrue(_app.View.Document.IsDirty, "an export is not a save");
        _app.Window.HandleKey(Key.E, ModifierKeys.Control | ModifierKeys.Shift);
        _app.Window.HandleKey(Key.S, ModifierKeys.Control);
        Assert.IsFalse(_app.View.Document.IsDirty);

        Assert.HasCount(1, SvgFile.Read(File.ReadAllText(PathOf("a.svg"))).Elements);
        Assert.AreEqual("image/png", ImageData.FromBytes(File.ReadAllBytes(PathOf("a.png"))).Mime);
        Assert.AreEqual("image/jpeg", ImageData.FromBytes(File.ReadAllBytes(PathOf("a.jpg"))).Mime);
        Assert.HasCount(3, Directory.GetFiles(_folder), "no temporary files left behind");
    }

    [TestMethod]
    public void OpenedSvg_SavesBackToTheSameFile()
    {
        File.WriteAllText(PathOf("a.svg"), SvgFile.Write([new LineElement { End = new(50, 50) }]));
        _app.Window.OpenPath(PathOf("a.svg"));
        Assert.HasCount(1, _app.Elements);
        Assert.AreEqual(PathOf("a.svg"), _app.View.Document.SvgPath);
        Assert.IsFalse(_app.View.Document.IsDirty);
    }

    [TestMethod]
    public void OpenedPicture_IsProtectedFromSilentOverwrite()
    {
        File.WriteAllBytes(PathOf("shot.png"), Renderer.Encode(Pictures.Screenshot(), ".png"));
        _app.Window.OpenPath(PathOf("shot.png"));
        Assert.IsNull(_app.View.Document.SvgPath, "the first export has to ask for a name");
        Assert.AreEqual("shot-annotated", _app.View.Document.SuggestedName);
    }
}
