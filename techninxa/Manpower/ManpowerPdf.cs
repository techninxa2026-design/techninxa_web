using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public sealed record ManpowerWageLine(int UserId,string Name,DateOnly Date,string Group,
    decimal RegularHours,decimal OvertimeHours,decimal Rate,decimal Multiplier)
{
    public decimal RegularPay=>Math.Round(RegularHours*Rate,2,MidpointRounding.AwayFromZero);
    public decimal OvertimePay=>Math.Round(OvertimeHours*Rate*Multiplier,2,MidpointRounding.AwayFromZero);
    public decimal Gross=>RegularPay+OvertimePay;
}

public sealed class ManpowerPdf(ApplicationDbContext db,ManpowerOcr ocr,IConfiguration config)
{
    private static readonly XColor Navy=XColor.FromArgb(7,26,46);
    private static readonly XColor Orange=XColor.FromArgb(252,75,9);
    private static readonly XColor Green=XColor.FromArgb(19,122,75);
    private static readonly XColor Red=XColor.FromArgb(185,28,28);
    private static readonly object FontGate=new();
    private static bool _fontConfigured;
    private void ConfigureFonts()
    {
        if(_fontConfigured)return;
        lock(FontGate)
        {
            if(_fontConfigured)return;
            if(GlobalFontSettings.FontResolver==null)
                GlobalFontSettings.FontResolver=new ManpowerFontResolver(config);
            _fontConfigured=true;
        }
    }
    public async Task<List<MmAttendance>> Current(DateOnly start,DateOnly end,int? groupId,CancellationToken ct)
    {
        var query=db.MmAttendances.AsNoTracking().Where(x=>x.WorkDate>=start&&x.WorkDate<=end);
        if(groupId.HasValue)query=query.Where(x=>x.GroupId==groupId.Value);
        var all=await query.ToListAsync(ct);
        return all.GroupBy(x=>new{x.GroupId,x.WorkDate})
            .Select(g=>g.OrderByDescending(x=>x.PublishedAt).ThenByDescending(x=>x.Id).First())
            .OrderBy(x=>x.WorkDate).ThenBy(x=>x.GroupNameSnapshot).ToList();
    }
    public async Task<List<ManpowerWageLine>> Payroll(int year,int month,int? groupId,CancellationToken ct)
    {
        var date=new DateOnly(year,month,1);
        var reports=await Current(date,date.AddMonths(1).AddDays(-1),groupId,ct);
        var ids=reports.Select(x=>x.Id).ToList();
        var entries=await db.MmAttendanceItems.AsNoTracking().Where(x=>ids.Contains(x.AttendanceId))
            .ToListAsync(ct);
        var live=await db.MmUsers.AsNoTracking().Where(x=>entries.Select(e=>e.UserId).Contains(x.Id))
            .ToDictionaryAsync(x=>x.Id,ct);
        var map=reports.ToDictionary(x=>x.Id);
        return entries.Where(x=>x.Present&&x.Hours>0).Select(x=>{
            var report=map[x.AttendanceId];
            var rate=x.HourlyRateSnapshot??(live.TryGetValue(x.UserId,out var u)?u.HourlyRate:0m)??0m;
            return new ManpowerWageLine(x.UserId,x.NameSnapshot,report.WorkDate,report.GroupNameSnapshot,
                Math.Min(x.Hours,8m),Math.Max(0m,x.Hours-8m),rate,report.OvertimeMultiplier);
        }).OrderBy(x=>x.Name).ThenBy(x=>x.Date).ToList();
    }

    private sealed class Printer
    {
        private readonly PdfDocument _pdf=new();
        private PdfPage _page=null!;
        private XGraphics _g=null!;
        private readonly XFont _body=new("CytechSans",9);
        private readonly XFont _small=new("CytechSans",7);
        private readonly XFont _bold=new("CytechSans",11,XFontStyleEx.Bold);
        private readonly XFont _title=new("CytechSans",17,XFontStyleEx.Bold);
        private double _y;
        private readonly string _heading,_date;
        public Printer(string heading,string date){_heading=heading;_date=date;NewPage();}
        private void NewPage()
        {
            _g?.Dispose();
            _page=_pdf.AddPage();_page.Size=PdfSharp.PageSize.A4;
            _g=XGraphics.FromPdfPage(_page);
            _g.DrawRectangle(new XSolidBrush(Navy),0,0,_page.Width.Point,71);
            _g.DrawString("CYTECH  /  ENGINEERING",_title,XBrushes.White,new XRect(31,17,440,26),XStringFormats.TopLeft);
            _g.DrawString(_heading.ToUpperInvariant(),_small,new XSolidBrush(Orange),
                new XRect(33,44,420,18),XStringFormats.TopLeft);
            _g.DrawString(_date,_small,XBrushes.White,
                new XRect(_page.Width.Point-155,46,125,13),XStringFormats.TopRight);
            _y=90;
        }
        private void Ensure(double h){if(_y+h>_page.Height.Point-50)NewPage();}
        public void Heading(string text)
        {
            Ensure(33);_g.DrawString(text,_bold,new XSolidBrush(Navy),
                new XRect(32,_y,_page.Width.Point-64,22),XStringFormats.TopLeft);
            _y+=26;
        }
        public void Text(string text,XColor? color=null,bool strong=false)
        {
            var usable=105;
            foreach(var raw in text.Replace("\r","").Split('\n'))
            {
                var part=raw;
                while(part.Length>usable)
                {
                    var cut=part.LastIndexOf(' ',Math.Min(usable,part.Length-1));
                    if(cut<20)cut=usable;
                    Line(part[..cut],color,strong);
                    part=part[cut..].TrimStart();
                }
                Line(part,color,strong);
            }
        }
        private void Line(string text,XColor? color,bool strong)
        {
            Ensure(16);_g.DrawString(text,strong?_bold:_body,new XSolidBrush(color??Navy),
                new XRect(32,_y,_page.Width.Point-64,15),XStringFormats.TopLeft);_y+=17;
        }
        public void Spacer(int px=8){Ensure(px);_y+=px;}
        public void Row(params string[] cells)
        {
            Ensure(27);
            var start=32.0;var width=(_page.Width.Point-64)/cells.Length;
            for(int i=0;i<cells.Length;i++)
            {
                if(i%2==0)_g.DrawRectangle(new XSolidBrush(XColor.FromArgb(242,246,250)),start+i*width,_y,width,24);
                var value=cells[i].Length>36?cells[i][..33]+"...":cells[i];
                _g.DrawString(value,_small,new XSolidBrush(Navy),
                    new XRect(start+i*width+5,_y+7,width-8,18),XStringFormats.TopLeft);
            }
            _y+=27;
        }
        public void Photo(string path,string title)
        {
            NewPage();Heading("WORK PERMIT ATTACHMENT");
            Text(title);Spacer(10);
            if(!File.Exists(path)){Text("Photograph missing from local storage.",Red,true);return;}
            try
            {
                using var stream=File.OpenRead(path);
                using var image=XImage.FromStream(stream);
                var ratio=Math.Min((_page.Width.Point-64)/image.PointWidth,
                    (_page.Height.Point-_y-42)/image.PointHeight);
                var width=image.PointWidth*ratio;
                var height=image.PointHeight*ratio;
                _g.DrawImage(image,32,_y,width,height);_y+=height+8;
            }
            catch(Exception){Text("Unable to embed this image; verify stored photo.",Red,true);}
        }
        public byte[] Save()
        {
            _g.Dispose();
            foreach(var page in _pdf.Pages)
            {
                using var footer=XGraphics.FromPdfPage(page,XGraphicsPdfPageOptions.Append);
                footer.DrawString("CYTECH MANPOWER  /  INTERNAL",_small,new XSolidBrush(Navy),
                    new XRect(32,page.Height.Point-32,300,15),XStringFormats.TopLeft);
            }
            using var ms=new MemoryStream();_pdf.Save(ms,false);_pdf.Dispose();return ms.ToArray();
        }
    }
    public async Task<byte[]> Daily(DateOnly date,int? groupId,bool includePhotos,CancellationToken ct)
    {
        ConfigureFonts();
        var reports=await Current(date,date,groupId,ct);
        if(reports.Count==0)throw new InvalidOperationException("No attendance for the chosen date.");
        var ids=reports.Select(x=>x.Id).ToList();
        var entries=await db.MmAttendanceItems.AsNoTracking().Where(x=>ids.Contains(x.AttendanceId))
            .OrderBy(x=>x.Id).ToListAsync(ct);
        var approvals=await db.MmApprovals.AsNoTracking().Where(x=>ids.Contains(x.AttendanceId)).ToListAsync(ct);
        var page=new Printer("DAILY ATTENDANCE REGISTER",date.ToString("yyyy-MM-dd"));
        page.Heading("Daily attendance / "+date);
        page.Text("Current report for each group and date. Superseded revisions are excluded.");
        page.Text("Groups: "+reports.Count+"  |  Present: "+entries.Count(x=>x.Present)+
            "  |  Absent: "+entries.Count(x=>!x.Present)+"  |  Total: "+
            entries.Sum(x=>x.Hours).ToString("0.##")+"h  |  OT: "+
            entries.Sum(x=>Math.Max(0m,x.Hours-8m)).ToString("0.##")+"h");
        page.Text("Counts are worker-group entries, not necessarily unique employees.");
        foreach(var a in reports)
        {
            page.Spacer(12);
            page.Heading(a.GroupNameSnapshot);
            page.Text("Permit PTW: "+(string.IsNullOrEmpty(a.PermitCode)?"Legacy / no scan":a.PermitCode)+
                "  |  Published: "+a.PublishedAt.ToString("yyyy-MM-dd HH:mm"));
            var approved=approvals.Where(x=>x.AttendanceId==a.Id).ToList();
            page.Text(approved.Count>0?"ENGINEER APPROVED":"NOT YET APPROVED",approved.Count>0?Green:Red,true);
            foreach(var x in approved)page.Text(x.EngineerNameSnapshot+"  /  "+
                x.ApprovedAt.ToString("yyyy-MM-dd HH:mm"),Green);
            page.Row("WORKER","STATUS","REGULAR","OVERTIME","TOTAL");
            foreach(var x in entries.Where(x=>x.AttendanceId==a.Id))
                page.Row(x.NameSnapshot,x.Present?"Present":"Absent",Math.Min(8m,x.Hours).ToString("0.##")+"h",
                    Math.Max(0m,x.Hours-8m).ToString("0.##")+"h",x.Hours.ToString("0.##")+"h");
            page.Text("Shift hours: "+entries.Where(x=>x.AttendanceId==a.Id).Sum(x=>x.Hours).ToString("0.##")+"h");
        }
        page.Spacer(15);page.Text("Prepared by: __________________   Reviewed by: __________________");
        page.Text("Engineer approval confirms attendance review; it is not permit authorization.");
        if(includePhotos)
            foreach(var a in reports)
                if(!string.IsNullOrWhiteSpace(a.PermitPhoto))
                    page.Photo(ocr.PrivateFile("permits",a.PermitPhoto),a.GroupNameSnapshot+"  /  PTW "+a.PermitCode);
        return page.Save();
    }
    public async Task<byte[]> Monthly(int year,int month,int? groupId,CancellationToken ct)
    {
        ConfigureFonts();
        var lines=await Payroll(year,month,groupId,ct);
        var page=new Printer("MONTHLY GROSS WAGE REGISTER",year+"-"+month.ToString("00"));
        page.Heading("Gross wage report / "+year+"-"+month.ToString("00"));
        page.Text("8 hours = one regular day. Additional hours = overtime at the saved multiplier.");
        page.Text("Rates and overtime multipliers are captured when each attendance report is published.");
        page.Text("This is a gross wage estimate; not proof of payment or statutory payslip.");
        var groups=lines.GroupBy(x=>new{x.UserId,x.Name}).OrderBy(x=>x.Key.Name);
        foreach(var worker in groups)
        {
            page.Spacer(9);
            page.Heading(worker.Key.Name);
            page.Text("Regular hours: "+worker.Sum(x=>x.RegularHours).ToString("0.##")+
                "  |  OT hours: "+worker.Sum(x=>x.OvertimeHours).ToString("0.##")+
                "  |  GROSS BDT: "+worker.Sum(x=>x.Gross).ToString("N2"),Green,true);
            page.Row("DATE","GROUP","RATE (BDT)","REGULAR","OT","GROSS");
            foreach(var line in worker)
                page.Row(line.Date.ToString("MM-dd"),line.Group,line.Rate.ToString("0.##"),
                    line.RegularPay.ToString("0.##"),line.OvertimePay.ToString("0.##"),line.Gross.ToString("0.##"));
        }
        page.Spacer(12);
        page.Heading("MONTH TOTAL / BDT "+lines.Sum(x=>x.Gross).ToString("N2"));
        page.Text("Regular pay: BDT "+lines.Sum(x=>x.RegularPay).ToString("N2")+
            "  |  Overtime pay: BDT "+lines.Sum(x=>x.OvertimePay).ToString("N2"));
        page.Text("Prepared by: __________________   Approved by: __________________");
        return page.Save();
    }
}

public sealed class ManpowerFontResolver(IConfiguration config):IFontResolver
{
    private byte[]? _font;
    public string DefaultFontName=>"CytechSans";
    public FontResolverInfo? ResolveTypeface(string familyName,bool isBold,bool isItalic)=>
        new("CytechSans");
    public byte[] GetFont(string faceName)
    {
        if(_font!=null)return _font;
        var paths=new[]{
            config["Manpower:PdfFontPath"],
            @"C:\Windows\Fonts\arial.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/liberation2/LiberationSans-Regular.ttf"
        };
        var path=paths.FirstOrDefault(p=>!string.IsNullOrWhiteSpace(p)&&File.Exists(p));
        if(path==null)throw new InvalidOperationException("Configure Manpower__PdfFontPath to a readable TrueType font file.");
        return _font=File.ReadAllBytes(path);
    }
}
