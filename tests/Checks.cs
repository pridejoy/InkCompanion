using InkCompanion;
using SkiaSharp;
using Xunit;

public class Checks
{
    private static DateTime Friday => new(2026,12,25,9,0,0);
    private static Journal Memory() => new(":memory:");

    [Fact]
    public void DailyQuestsAndFridayRule()
    {
        using var j=Memory();
        Assert.True(j.Record("ship",Friday));
        Assert.False(j.Record("ship",Friday));
        Assert.False(j.Record("ship",Friday.AddDays(1)));
        Assert.True(j.Record("read",Friday));Assert.False(j.Record("read",Friday));
        Assert.True(j.Record("read",Friday.AddDays(1)));
        Assert.Equal(115,j.Read(Friday).Today);
        Assert.Equal(130,j.Read(Friday.AddDays(1)).Total);
        Assert.Equal(2,j.Read(Friday.AddDays(1)).Days);
        Assert.Equal(0,j.Read(Friday.AddDays(8)).Days);
    }

    [Fact]
    public void UndoNeverRemovesGitOrYesterdaysEntry()
    {
        using var j=Memory();
        Assert.True(j.Record("fix",Friday)); Assert.True(j.Record("fix",Friday));
        Assert.True(j.Record("git",Friday,"abc")); Assert.False(j.Record("git",Friday,"abc"));
        Assert.False(j.Undo(Friday.AddDays(1)));
        Assert.True(j.Undo(Friday));Assert.True(j.Undo(Friday));Assert.False(j.Undo(Friday));
        Assert.Equal(5,j.Read(Friday).Total);
        Assert.Equal(1,j.Read(Friday).Commits);
    }

    [Fact]
    public void SettingsAndJournalSurviveRestart()
    {
        var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
        try {
            using(var j=new Journal(path))
            {
                j.Save(new Options { Goal="下午 '预览' 中文", Yellow=true });
                j.Record("ship",Friday);j.Put("slot","sample");
            }
            using var reopened=new Journal(path);
            Assert.Equal("下午 '预览' 中文",reopened.Load().Goal);
            Assert.True(reopened.Load().Yellow);
            Assert.Equal("sample",reopened.Get("slot"));
            Assert.Equal(2,reopened.Read(Friday).Level);
        } finally { File.Delete(path); }
    }

    [Fact]
    public void NoWeekendOrCatchUpOrDuplicate()
    {
        var o=new Options{ Binding="sample" };
        Assert.Null(Schedule.Due(o,Friday,""));
        o.Schedule=true;
        Assert.Equal(Scene.Day,Schedule.Due(o,Friday.AddMinutes(9),""));
        Assert.Null(Schedule.Due(o,Friday.AddMinutes(10),""));
        Assert.Null(Schedule.Due(o,Friday,Schedule.Slot(Friday)));
        Assert.Null(Schedule.Due(o,Friday.AddDays(1),""));
        Assert.Equal(Scene.Night,Schedule.Due(o,Friday.AddHours(9),Schedule.Slot(Friday)));
        o.Binding="";Assert.Null(Schedule.Due(o,Friday,""));
    }

    [Fact]
    public void EncodingIsMsbFirstAndRowMajor()
    {
        var p=Enumerable.Repeat(SKColors.White,120000).ToArray();
        p[0]=SKColors.Black;p[1]=SKColors.Red;p[7]=SKColors.Red;
        p[400]=SKColors.Red;p[^1]=SKColors.Black;
        var b=Art.Encode(p);
        Assert.Equal(30000,b.Length);
        Assert.Equal(0x3E,b[0]); Assert.Equal(0xBE,b[15000]);
        Assert.Equal(0x7F,b[50]); Assert.Equal(0x7F,b[15050]);
        Assert.Equal(0xFE,b[14999]);Assert.Equal(255,b[29999]);
        Assert.Throws<ArgumentException>(()=>Art.Encode([]));
    }

    [Theory]
    [InlineData(244)]
    [InlineData(20)]
    [InlineData(102)]
    public void NoLostBytesAcrossPlaneBoundaries(int size)
    {
        var data=new byte[30000];new Random(42).NextBytes(data);
        var parts=Protocol.Packets(data,size).ToArray();int n=parts.Length/2;
        Assert.All(parts,b=>{Assert.Equal(0x30,b[0]);Assert.InRange(b.Length,3,size);});
        Assert.Equal(15,parts[0][1]);Assert.Equal(255,parts[n-1][1]);
        Assert.Equal(0,parts[n][1]);Assert.Equal(240,parts[^1][1]);
        Assert.Equal(data,parts.SelectMany(p=>p.Skip(2)).ToArray());
        Assert.Throws<ArgumentException>(()=>Protocol.Packets(data,2).ToArray());
    }
    [Fact]
    public void ExactNamedDeviceOnly()
    {
        Assert.True(Protocol.Matches("NRF_EPD_A1BC","a1bc"));
        Assert.True(Protocol.Matches("EPD_1234","1234"));
        Assert.False(Protocol.Matches("EPD_1234-other","1234"));
        Assert.False(Protocol.Matches("EPD_1234","123"));Assert.False(Protocol.Matches("EPD_XYZ0","XYZ0"));
    }

    [Fact]
    public void AllStatesAndPalettes()
    {
        foreach(var scene in Enum.GetValues<Scene>())
        foreach(bool yellow in new[]{false,true})
        foreach(int total in new[]{0,185,460})
        {
            var o=new Options { Goal="写完退款接口",Tomorrow="先补一条超时测试", Yellow=yellow };
            var f=Art.Render(o,new(total,35,4,5,"",[]),scene,Friday);
            using var bmp=SKBitmap.Decode(f.Png);
            Assert.Equal(400,bmp.Width);Assert.Equal(300,bmp.Height);
            Assert.Equal(3,bmp.Pixels.Distinct().Count());
            Assert.Contains(yellow?SKColors.Yellow:SKColors.Red,bmp.Pixels);
            Assert.Equal(f.Planes,Art.Encode(bmp.Pixels));
            Sample($"{scene}-{total}-{yellow}.png",f.Png);
        }
    }

    private static void Sample(string name, byte[] bytes)
    {
        if(Environment.GetEnvironmentVariable("INK_TEST_PREVIEWS") is string path)
        {
            Directory.CreateDirectory(path);
            File.WriteAllBytes(Path.Combine(path,name),bytes);
        }
    }

    [Fact]
    public async Task GitUsesCurrentIdentityAndDeduplicates()
    {
        var repo=Directory.CreateTempSubdirectory("ink-test-");
        try
        {
            async Task Git(params string[] args)=>await Integration.Git(repo.FullName,args);
            await Git("init","-b","main");
            await Git("config","user.name","Sample");await Git("config","user.email","one@example.invalid");
            await Git("-c","commit.gpgsign=false","commit","--allow-empty","-m","first");
            await Git("-c","commit.gpgsign=false","-c","user.email=two@example.invalid","commit","--allow-empty","-m","other");
            string hash=Assert.Single(await Integration.Today(repo.FullName,DateTime.Now));
            using var j=Memory();Assert.True(j.Record("git",DateTime.Now,hash));
            Assert.False(j.Record("git",DateTime.Now,hash));
        } finally {
            foreach(var f in repo.EnumerateFiles("*",SearchOption.AllDirectories))f.IsReadOnly=false;
            repo.Delete(true);
        }
    }

    [Fact]
    public void DesktopStartsOffline()
    {
        Exception? problem=null;
        var thread=new Thread(()=>{
            try{
                using var j=Memory();
                using var window=new Desk(j);
                window.ShowInTaskbar=false;
                window.Opacity=0;
                window.Show();
                using var bmp=new Bitmap(window.Width,window.Height);
                window.DrawToBitmap(bmp,new Rectangle(Point.Empty,window.Size));
                using var ms=new MemoryStream();
                bmp.Save(ms,System.Drawing.Imaging.ImageFormat.Png);
                Sample("Desktop.png",ms.ToArray());
                Assert.True(bmp.GetPixel(40,120).R < 120);
                var tabs=window.Controls[0].Controls.OfType<TabControl>().Single();
                Assert.Equal(3,tabs.TabCount);
                for(int i=1;i<3;i++)
                {
                    tabs.SelectedIndex=i;
                    window.DrawToBitmap(bmp,new Rectangle(Point.Empty,window.Size));
                    using var next=new MemoryStream();
                    bmp.Save(next,System.Drawing.Imaging.ImageFormat.Png);
                    Sample($"Tab{i}.png", next.ToArray());
                }
            } catch(Exception e) {problem=e;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));Assert.Null(problem);
    }
}
