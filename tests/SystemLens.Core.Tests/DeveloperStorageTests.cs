using SystemLens.Core.Storage;

namespace SystemLens.Core.Tests;

public class DeveloperStorageTests
{
    private readonly FakeDisk _disk = new();

    private IReadOnlyList<DeveloperItem> Find() => DeveloperStorage.Find(_disk.Scan().Root);

    [Fact]
    public void Each_folder_belongs_to_the_project_beside_it()
    {
        _disk.File(@"C:\code\shop\package.json", 1).File(@"C:\code\shop\node_modules\a\index.js", 500)
            .File(@"C:\code\api\Api.csproj", 1).File(@"C:\code\api\bin\Api.dll", 40).File(@"C:\code\api\obj\x", 30)
            .File(@"C:\code\tool\Cargo.toml", 1).File(@"C:\code\tool\target\t", 20)
            .File(@"C:\code\notes\my-env\pyvenv.cfg", 10);
        Assert.Equal(
            [(DeveloperKind.NodePackages, @"C:\code\shop"), (DeveloperKind.DotNetOutput, @"C:\code\api"), (DeveloperKind.DotNetOutput, @"C:\code\api"), (DeveloperKind.RustOutput, @"C:\code\tool"), (DeveloperKind.PythonEnvironment, @"C:\code\notes")],
            Find().Select(i => (i.Kind, i.Owner)));
    }

    [Theory]
    [InlineData(@"C:\photos\bin\a.raw")]
    [InlineData(@"C:\work\target\plan.docx")]
    [InlineData(@"C:\work\build\model.stl")]
    [InlineData(@"C:\work\node_modules\a.js")]
    public void A_folder_name_without_a_project_beside_it_proves_nothing(string file)
    {
        _disk.File(file, 100);
        Assert.Empty(Find());
    }

    [Theory]
    [InlineData(@"C:\Program Files\App")]
    [InlineData(@"C:\Users\me\AppData\Local\Programs\Editor")]
    [InlineData(@"C:\Users\me\.vscode\extensions\x")]
    [InlineData(@"C:\code\shop\node_modules\inner")]
    public void Parts_of_installed_programs_are_left_out(string folder)
    {
        _disk.File(folder + @"\package.json", 1).File(folder + @"\node_modules\a.js", 100);
        Assert.Empty(Find());
    }

    [Fact]
    public void Scanning_from_inside_an_installed_program_finds_nothing_either()
    {
        _disk.File(@"C:\Program Files\App\package.json", 1).File(@"C:\Program Files\App\node_modules\a.js", 100);
        DirectoryNode inside = new StorageScanner(_disk).Scan(@"C:\Program Files\App", null, CancellationToken.None).Root;
        Assert.Empty(DeveloperStorage.Find(inside));
    }

    [Fact]
    public void A_link_is_never_offered()
    {
        _disk.File(@"C:\code\shop\package.json", 1).Folder(@"C:\code\shop\node_modules", FileAttributes.ReparsePoint, FakeDisk.Junction);
        Assert.Empty(Find());
    }

    [Fact]
    public void The_project_date_ignores_what_tools_made()
    {
        long old = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
        long recent = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
        _disk.File(@"C:\code\shop\package.json", 1, writtenTicks: old).File(@"C:\code\shop\node_modules\a.js", 100, writtenTicks: recent);
        Assert.Equal(old, Assert.Single(Find()).ProjectChangedTicks);
    }

    [Fact]
    public void Virtual_disks_are_shown_but_cannot_be_made_again()
    {
        _disk.File(@"C:\Users\me\AppData\Local\Docker\wsl\disk\docker_data.vhdx", 300)
            .File(@"C:\Users\me\AppData\Local\Packages\CanonicalGroupLimited.Ubuntu_79r\LocalState\ext4.vhdx", 200)
            .File(@"C:\Users\me\AppData\Local\wsl\{1f}\ext4.vhdx", 100)
            .File(@"C:\machines\server.vhdx", 900);
        IReadOnlyList<DeveloperItem> found = Find();
        Assert.Equal(["Docker Desktop", "Ubuntu", "Linux (WSL)"], found.Select(i => i.Owner));
        Assert.All(found, i => Assert.False(i.CanBeMadeAgain));
    }
}
