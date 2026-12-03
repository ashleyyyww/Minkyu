namespace Android.Content;
public sealed class Context(string directory, string assets)
{
    public Context ApplicationContext => this;
    public TestDirectory FilesDir { get; } = new(directory);
    public TestAssets Assets { get; } = new(assets);
}
public sealed class TestDirectory(string path) { public string AbsolutePath => path; }
public sealed class TestAssets(string path) { public Stream Open(string name) => File.OpenRead(Path.Combine(path, name)); }
