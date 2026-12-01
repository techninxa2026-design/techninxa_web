using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Techninxa.Manpower;

/// <summary>
/// Offline OCR through the installed Tesseract executable. Fails closed if
/// unavailable, blurry, cropped, rotated, ambiguous or below minimum resolution.
/// This is a readability safeguard, not a verification of work-permit authenticity.
/// </summary>
public sealed class ManpowerPermitReader(IConfiguration config, IWebHostEnvironment env, ILogger<ManpowerPermitReader> logger)
{
    private static readonly Regex Serial = new(@"^\d{5}$",RegexOptions.Compiled);
    public string EvidenceRoot {
        get {
            var configured=config["Manpower:EvidenceDirectory"];
            var root=string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(env.ContentRootPath,"App_Data","Manpower","Permits")
                : configured;
            Directory.CreateDirectory(root);
            return root;
        }
    }
    public sealed record Scan(string Code, string PrivateFileName, DateTime ScannedAtUtc);
    private sealed record Token(string Text,int Level,int Left,int Top,int Width,int Height,float Confidence);

    public async Task<Scan> ReadAndStoreAsync(IFormFile upload,CancellationToken ct)
    {
        if(upload is null || upload.Length<30_000 || upload.Length>20*1024*1024)
            throw new InvalidOperationException("Scan the full permit clearly (30 KB to 20 MB).");
        var extension=Path.GetExtension(upload.FileName).ToLowerInvariant();
        if(extension is not (".jpg" or ".jpeg" or ".png" or ".webp"))
            throw new InvalidOperationException("Work Permit must be a JPG, PNG or WEBP image.");

        var root=EvidenceRoot;
        var filename=Guid.NewGuid().ToString("N")+extension;
        var path=Path.Combine(root,filename);
        try {
            await using(var target=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await upload.CopyToAsync(target,ct);
            await using(var input=File.OpenRead(path)) {
                var header=new byte[12];
                if(await input.ReadAsync(header,ct)<12 || !ValidSignature(extension,header))
                    throw new InvalidOperationException("The uploaded file is not a valid supported image.");
            }
            // Try all right-angle orientations; a phone photo may be sideways.
            // The accepted photo is normalized before it is permanently retained.
            var foundCode=(string?)null;
            foreach(var angle in new[]{0,90,270,180}){
                var probe=path;
                try{
                    if(angle!=0){
                        probe=Path.Combine(root,Guid.NewGuid().ToString("N")+extension);
                        await RotateAsync(path,probe,angle,ct);
                    }
                    var tsv=await RunTesseractAsync(probe,ct);
                    var candidate=ReadSerial(tsv);
                    if(candidate==null)continue;
                    foundCode=candidate;
                    if(probe!=path)File.Copy(probe,path,overwrite:true);
                    break;
                }
                finally{
                    if(probe!=path){try{File.Delete(probe);}catch{}}
                }
            }
            if(foundCode==null)
                throw new InvalidOperationException("The printed five-digit PTW number was not clearly detected. Capture the whole page in bright, even light.");
            return new Scan(foundCode,filename,DateTime.UtcNow);
        }catch {
            try{File.Delete(path);}catch(Exception e){logger.LogWarning(e,"Unable to remove invalid permit scan");}
            throw;
        }
    }
    public string Resolve(string filename)
    {
        if(!Regex.IsMatch(filename,@"^[a-f0-9]{32}\.(jpg|jpeg|png|webp)$"))
            throw new InvalidOperationException("Invalid permit file reference.");
        return Path.Combine(EvidenceRoot,filename);
    }
    public void Remove(string filename) {
        try{File.Delete(Resolve(filename));}catch(Exception e){logger.LogWarning(e,"Unable to clean up permit {FileName}",filename);}
    }
    internal static string? ReadSerial(string tsv){
        var rows=tsv.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        if(rows.Length<10)return null;
        var tokens=new List<Token>();
        foreach(var line in rows.Skip(1)){
            var cols=line.TrimEnd('\r').Split('\t');
            if(cols.Length<12)continue;
            if(!int.TryParse(cols[0],out var level) ||
               !int.TryParse(cols[6],out var left) ||
               !int.TryParse(cols[7],out var tokenTop) ||
               !int.TryParse(cols[8],out var width) ||
               !int.TryParse(cols[9],out var height) ||
               !float.TryParse(cols[10],NumberStyles.Float,CultureInfo.InvariantCulture,out var confidence))
                continue;
            tokens.Add(new Token(cols[11].Trim(),level,left,tokenTop,width,height,confidence));
        }
        var page=tokens.FirstOrDefault(x=>x.Level==1);
        if(page==null||page.Width<750||page.Height<1000||page.Width>=page.Height)return null;
        var words=tokens.Where(x=>x.Level==5&&x.Confidence>=0&&x.Text.Length>0).ToList();
        var combined=string.Join(' ',words.Select(x=>x.Text)).ToLowerInvariant();
        if(!combined.Contains("permit")||!combined.Contains("work")||
           !(combined.Contains("location")||combined.Contains("description"))||
           !(combined.Contains("part")||combined.Contains("precaution")||combined.Contains("pre-permit")))
            return null;
        var candidates=words.Where(x=>Serial.IsMatch(x.Text)&&
            x.Left>=page.Width*.53&&x.Top<page.Height*.40&&
            x.Height>=12&&x.Width>=22&&x.Confidence>=60).ToList();
        var codes=candidates.Select(x=>x.Text).Distinct().ToList();
        if(codes.Count!=1)return null;
        var top=string.Join(' ',words.Where(x=>x.Top<page.Height*.42).Select(x=>x.Text)).ToLowerInvariant();
        if(!top.Contains("ptw")&&!top.Contains("permit"))return null;
        return codes[0];
    }
    private async Task RotateAsync(string source,string destination,int angle,CancellationToken ct){
        var executable=config["Manpower:ImageMagickExecutable"];
        if(string.IsNullOrWhiteSpace(executable))executable=OperatingSystem.IsWindows()?"magick":"convert";
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardOutput=true,RedirectStandardError=true};
        info.ArgumentList.Add(source);
        info.ArgumentList.Add("-rotate");
        info.ArgumentList.Add(angle.ToString(CultureInfo.InvariantCulture));
        info.ArgumentList.Add(destination);
        try{
            using var process=Process.Start(info)??throw new InvalidOperationException("Image rotation unavailable.");
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var err=process.StandardError.ReadToEndAsync(timeout.Token);
            try{await process.WaitForExitAsync(timeout.Token);}
            catch(OperationCanceledException){try{process.Kill(entireProcessTree:true);}catch{}throw new InvalidOperationException("Photo rotation timed out.");}
            if(process.ExitCode!=0)throw new InvalidOperationException("Image orientation conversion failed: "+(await err)[..Math.Min((await err).Length,150)]);
        }catch(System.ComponentModel.Win32Exception){
            throw new InvalidOperationException("Install ImageMagick to scan sideways Work Permit photos.");
        }
    }

    private static bool ValidSignature(string extension,byte[] header)=>
        extension switch {
            ".jpg" or ".jpeg"=>header[0]==0xff && header[1]==0xd8 && header[2]==0xff,
            ".png"=>header.Take(8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),
            ".webp"=>System.Text.Encoding.ASCII.GetString(header,0,4)=="RIFF" &&
                     System.Text.Encoding.ASCII.GetString(header,8,4)=="WEBP",
            _=>false
        };
    private async Task<string> RunTesseractAsync(string input,CancellationToken ct)
    {
        var exe=config["Manpower:TesseractExecutable"];
        if(string.IsNullOrWhiteSpace(exe))exe="tesseract";
        var psi=new ProcessStartInfo(exe) {
            RedirectStandardOutput=true,RedirectStandardError=true,
            UseShellExecute=false,CreateNoWindow=true
        };
        psi.ArgumentList.Add(input);
        psi.ArgumentList.Add("stdout");
        psi.ArgumentList.Add("--psm");psi.ArgumentList.Add("11");
        psi.ArgumentList.Add("tsv");
        try {
            using var process=Process.Start(psi)??throw new InvalidOperationException("Unable to launch OCR.");
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            var textTask=process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errorTask=process.StandardError.ReadToEndAsync(timeout.Token);
            try{await process.WaitForExitAsync(timeout.Token);}
            catch(OperationCanceledException){try{process.Kill(entireProcessTree:true);}catch{}throw new InvalidOperationException("OCR timed out. Try a smaller, sharper permit photo.");}
            var text=await textTask;
            var error=await errorTask;
            if(process.ExitCode!=0)throw new InvalidOperationException("Unable to read Work Permit image: "+error[..Math.Min(error.Length,180)]);
            return text;
        }catch(System.ComponentModel.Win32Exception){
            logger.LogError("Tesseract OCR executable is missing");
            throw new InvalidOperationException("Work Permit scanning is not installed on this server. Install Tesseract OCR first.");
        }
    }
}
