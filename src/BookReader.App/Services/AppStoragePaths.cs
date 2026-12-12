namespace BookReader.App.Services;

internal static class AppStoragePaths
{
    public static string LocalFolder
    {
        get
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BookReader");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public static string BooksFolder
    {
        get
        {
            var path = Path.Combine(LocalFolder, "Books");
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
