namespace InkCompanion;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args is ["--sample", var destination])
        {
            using var sample = new Journal(":memory:");
            var now = DateTime.Now;
            sample.Record("move", now);
            var card = Art.Render(new Options(), sample.Read(now), Scene.Day, now);
            using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
            stream.Write(card.Png);
            return;
        }
        using var single = new Mutex(true, @"Local\InkCompanion.492C7050", out bool first);
        if (!first) { MessageBox.Show("工位猫已经在运行，请查看系统托盘。"); return; }
        try
        {
            var home = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InkCompanion"));
            using var journal = new Journal(Path.Combine(home.FullName, "journal.db"));
            using var window = new Desk(journal);
            Application.Run(window);
        }
        catch (Exception e) { MessageBox.Show(e.Message, "工位猫启动失败"); }
    }
}
