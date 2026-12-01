using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Techninxa.Manpower;

public sealed record PermitScanResult(string Token,string Code,DateTime ScannedAt);
public sealed record ValidatedPermit(int OwnerId,string Code,string TemporaryFile,DateTime ScannedAt,DateTime ExpiresAt);
public sealed class ManpowerScanCache
{
    private readonly ConcurrentDictionary<string,ValidatedPermit> _pending=new();
    public string Add(int owner,string code,string photo)
    {
        // Never reuse a client-supplied code. The server creates the token.
        var token=Guid.NewGuid().ToString("N");
        var now=DateTime.UtcNow;
        foreach(var pair in _pending)
            if(pair.Value.ExpiresAt<now&&_pending.TryRemove(pair.Key,out var expired))
                try{File.Delete(expired.TemporaryFile);}catch(IOException){}
        _pending[token]=new(owner,code,photo,now,now.AddMinutes(20));
        return token;
    }
    public ValidatedPermit? Get(int user,string token)=>
        token.Length==32&&_pending.TryGetValue(token,out var item)&&item.OwnerId==user&&item.ExpiresAt>DateTime.UtcNow?item:null;
    public void Consume(string token)=>_pending.TryRemove(token,out _);
}

public sealed class ManpowerOcr(IConfiguration config,IWebHostEnvironment host,ILogger<ManpowerOcr> log)
{
    public string Root=>Path.Combine(host.ContentRootPath,"data","manpower");
    public static readonly Regex CodePattern=new(@"^\d{5}$",RegexOptions.Compiled|RegexOptions.CultureInvariant);
    private readonly string _executable=config["Manpower:OcrExecutable"] is {Length:>0} path?path:"tesseract";

    private sealed record TsvWord(string Text,int Left,int Top,int Width,int Height,double Confidence)
    {
        public int CenterX=>Left+Width/2;
        public int CenterY=>Top+Height/2;
    }
    private static List<TsvWord> Words(string tsv)
    {
        var items=new List<TsvWord>();
        foreach(var line in tsv.Split('\n').Skip(1))
        {
            var parts=line.TrimEnd('\r').Split('\t',12);
            if(parts.Length<12||!int.TryParse(parts[6],out var left)||
               !int.TryParse(parts[7],out var top)||!int.TryParse(parts[8],out var width)||
               !int.TryParse(parts[9],out var height)||!double.TryParse(parts[10],NumberStyles.Float,
                   CultureInfo.InvariantCulture,out var confidence)||string.IsNullOrWhiteSpace(parts[11]))continue;
            items.Add(new(parts[11].Trim(),left,top,width,height,confidence));
        }
        return items;
    }
    public static string? IdentifyPrintedCode(string tsv,int width,int height)
    {
        if(width<900||height<1100||height<=width)return null;
        var words=Words(tsv);
        var plain=Regex.Replace(string.Join(' ',words.Select(x=>x.Text)).ToLowerInvariant(),@"[^a-z0-9]+"," ");
        if(!plain.Contains("permit")||!plain.Contains("work")||
           !(plain.Contains("location")||plain.Contains("description")))return null;
        if(!words.Any(w=>w.Text.StartsWith("PTW",StringComparison.OrdinalIgnoreCase)&&
            w.CenterY<height*.4))return null;
        var candidates=words.Where(w=>CodePattern.IsMatch(w.Text)&&w.Confidence>=64&&
           w.CenterX>width*.55&&w.CenterY<height*.39&&w.Width>=26&&w.Height>=10).ToList();
        if(candidates.Select(x=>x.Text).Distinct().Count()!=1)return null;
        // The printed permit number is near the PTW No. label. A random 5-digit
        // date/location number elsewhere on the form is never accepted.
        var label=words.Where(w=>w.Text.StartsWith("PTW",StringComparison.OrdinalIgnoreCase)&&
           w.CenterX>width*.5&&w.CenterY<height*.35).ToList();
        if(candidates.Count==0)return null;
        // Some legitimate printed forms have the PTW No. caption obscured or
        // low-contrast. Accept only a uniquely recognized serial high in the
        // upper-right header after independent crop re-recognition.
        if(label.Count>0&&!candidates.Any(c=>label.Any(a=>
           Math.Abs(c.CenterX-a.CenterX)<width*.33&&
           Math.Abs(c.CenterY-a.CenterY)<height*.18)))return null;
        return candidates[0].Text;
    }
    private async Task<string> RunAsync(string file,int psm,string? whitelist,CancellationToken ct)
    {
        var psi=new ProcessStartInfo(_executable){UseShellExecute=false,RedirectStandardOutput=true,
            RedirectStandardError=true,CreateNoWindow=true};
        foreach(var arg in new[]{file,"stdout","-l","eng","--psm",psm.ToString()})
            psi.ArgumentList.Add(arg);
        if(whitelist!=null){psi.ArgumentList.Add("-c");psi.ArgumentList.Add("tessedit_char_whitelist="+whitelist);}
        if(psm==11)psi.ArgumentList.Add("tsv");
        using var proc=new Process {StartInfo=psi};
        try{proc.Start();}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {throw new InvalidOperationException("OCR service is unavailable. Install Tesseract OCR and set Manpower__OcrExecutable.");}
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(18));
        var output=proc.StandardOutput.ReadToEndAsync(timeout.Token);
        var error=proc.StandardError.ReadToEndAsync(timeout.Token);
        try{await proc.WaitForExitAsync(timeout.Token);}
        catch(OperationCanceledException){if(!proc.HasExited)proc.Kill(entireProcessTree:true);throw new InvalidOperationException("OCR timed out. Try a clearer image.");}
        var result=await output;
        var stderr=await error;
        if(proc.ExitCode!=0){log.LogWarning("Tesseract failure: {Error}",stderr);
            throw new InvalidOperationException("OCR could not process this image.");}
        return result;
    }
    public async Task<PermitScanResult> ScanAsync(int user,IFormFile file,ManpowerScanCache cache,CancellationToken ct)
    {
        if(file.Length is < 20_000 or > 15_000_000||
           file.ContentType is not ("image/jpeg" or "image/png"))
            throw new ArgumentException("Choose a full-page JPEG or PNG photo (20 KB to 15 MB).");
        using var buffer=new MemoryStream();
        await file.CopyToAsync(buffer,ct);
        if(buffer.Length>15_000_000)throw new ArgumentException("Image too large.");
        using var decoded=SKBitmap.Decode(buffer.ToArray());
        if(decoded==null||decoded.Width<900&&decoded.Height<900||
           decoded.Width>9000||decoded.Height>12000)
            throw new ArgumentException("Unreadable or low-resolution photo.");
        using var corrected=decoded.Width>decoded.Height?new SKBitmap(decoded.Height,decoded.Width):null;
        if(corrected!=null)
        {
            using var canvas=new SKCanvas(corrected);
            canvas.Translate(0,corrected.Height);
            canvas.RotateDegrees(-90);
            canvas.DrawBitmap(decoded,0,0);
            canvas.Flush();
        }
        var page=corrected??decoded;
        if(page.Width<900||page.Height<1100)
            throw new ArgumentException("Scan the entire permit page at higher resolution.");
        using var jpeg=page.Encode(SKEncodedImageFormat.Jpeg,95);
        if(jpeg==null)throw new ArgumentException("Cannot normalize photo.");
        Directory.CreateDirectory(Path.Combine(Root,"pending"));
        var temp=Path.Combine(Root,"pending",Guid.NewGuid().ToString("N")+".jpg");
        await File.WriteAllBytesAsync(temp,jpeg.ToArray(),ct);
        try
        {
            var tsv=await RunAsync(temp,11,null,ct);
            var code=IdentifyPrintedCode(tsv,page.Width,page.Height);
            if(code==null)throw new ArgumentException("Cannot locate a clear 5-digit printed PTW number near the form header.");
            var word=Words(tsv).First(w=>w.Text==code&&w.CenterX>page.Width*.55&&w.CenterY<page.Height*.39);
            var expand=Math.Max(16,word.Height);
            var left=Math.Max(0,word.Left-expand*2);
            var top=Math.Max(0,word.Top-expand);
            var right=Math.Min(page.Width,word.Left+word.Width+expand*2);
            var bottom=Math.Min(page.Height,word.Top+word.Height+expand);
            var contrast=LocalContrast(page,left,top,right,bottom);
            if(contrast<30)throw new ArgumentException("Permit number is too faint or blurred; retake the scan.");
            var cropFile=Path.Combine(Root,"pending",Guid.NewGuid().ToString("N")+".png");
            try
            {
                using var crop=new SKBitmap((right-left)*3,(bottom-top)*3);
                using(var canvas=new SKCanvas(crop))
                {
                    canvas.DrawBitmap(page,new SKRect(left,top,right,bottom),
                        new SKRect(0,0,crop.Width,crop.Height));
                }
                using var cropped=crop.Encode(SKEncodedImageFormat.Png,100);
                await File.WriteAllBytesAsync(cropFile,cropped.ToArray(),ct);
                var verified=Regex.Replace(await RunAsync(cropFile,7,"0123456789",ct),@"\s+","");
                if(verified!=code)throw new ArgumentException("Permit number verification failed. Retake a sharper photograph.");
            }
            finally{try{File.Delete(cropFile);}catch(IOException){}}
            var token=cache.Add(user,code,temp);
            return new(token,code,DateTime.UtcNow);
        }
        catch
        {
            try{File.Delete(temp);}catch(IOException){}
            throw;
        }
    }
    private static double LocalContrast(SKBitmap image,int x1,int y1,int x2,int y2)
    {
        int min=255,max=0;double edges=0;var count=0;
        for(int y=y1+1;y<y2-1;y+=2)for(int x=x1+1;x<x2-1;x+=2)
        {
            int gray(SKColor c)=>(c.Red*299+c.Green*587+c.Blue*114)/1000;
            var v=gray(image.GetPixel(x,y));min=Math.Min(min,v);max=Math.Max(max,v);
            edges+=Math.Abs(4*v-gray(image.GetPixel(x-1,y))-gray(image.GetPixel(x+1,y))-
                          gray(image.GetPixel(x,y-1))-gray(image.GetPixel(x,y+1)));count++;
        }
        if(count==0)return 0;
        return Math.Min(max-min,edges/count*4);
    }
    public async Task<string> SaveGroupImageAsync(IFormFile image,CancellationToken ct)
    {
        if(image.Length is < 100 or > 5_000_000||image.ContentType is not ("image/jpeg" or "image/png" or "image/webp"))
            throw new ArgumentException("Select a JPG, PNG or WEBP cover under 5 MB.");
        using var ms=new MemoryStream();await image.CopyToAsync(ms,ct);
        using var bmp=SKBitmap.Decode(ms.ToArray());
        if(bmp==null||bmp.Width<80||bmp.Height<80||bmp.Width>7000||bmp.Height>7000)
            throw new ArgumentException("Invalid group image.");
        Directory.CreateDirectory(Path.Combine(Root,"groups"));
        var name=Guid.NewGuid().ToString("N")+".jpg";
        using var normalized=bmp.Encode(SKEncodedImageFormat.Jpeg,85);
        await File.WriteAllBytesAsync(Path.Combine(Root,"groups",name),normalized.ToArray(),ct);
        return name;
    }
    public string PrivateFile(string category,string name)
    {
        if(!Regex.IsMatch(name,@"^[a-f0-9]{32}\.(jpg|png)$"))throw new ArgumentException("Invalid image name.");
        return Path.Combine(Root,category,name);
    }
}
