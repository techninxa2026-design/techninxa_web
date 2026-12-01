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
            var tsv=await RunTesseractAsync(path,ct);
            var rows=tsv.Split('\n',StringSplitOptions.RemoveEmptyEntries);
            if(rows.Length<10)throw new InvalidOperationException("Work Permit scan is unreadable.");
            var tokens=new List<Token>();
            foreach(var line in rows.Skip(1)) {
                var columns=line.TrimEnd('\r').Split('\t');
                if(columns.Length<12)continue;
                if(!int.TryParse(columns[0],out var level) ||
                   !int.TryParse(columns[6],out var left) ||
                   !int.TryParse(columns[7],out var tokenTop) ||
                   !int.TryParse(columns[8],out var width) ||
                   !int.TryParse(columns[9],out var height) ||
                   !float.TryParse(columns[10],NumberStyles.Float,CultureInfo.InvariantCulture,out var confidence))
                    continue;
                tokens.Add(new Token(columns[11].Trim(),level,left,tokenTop,width,height,confidence));
            }
            var page=tokens.FirstOrDefault(x=>x.Level==1);
            if(page is null || page.Width<750 || page.Height<1000 || page.Width>=page.Height)
                throw new InvalidOperationException("Use a high-resolution portrait photo showing the entire permit.");
            var words=tokens.Where(x=>x.Level==5 && x.Confidence>=0 && x.Text.Length>0).ToList();
            var combined=string.Join(' ',words.Select(x=>x.Text)).ToLowerInvariant();
            if(!combined.Contains("permit") || !combined.Contains("work") ||
                !(combined.Contains("location") || combined.Contains("description")) ||
                !(combined.Contains("part") || combined.Contains("precaution") || combined.Contains("pre-permit")))
                throw new InvalidOperationException("The full Work Permit page could not be recognized. Retake it in good light.");

            var candidates=words.Where(x=>Serial.IsMatch(x.Text) &&
                x.Left>=page.Width*.53 && x.Top<page.Height*.40 &&
                x.Height>=12 && x.Width>=22 && x.Confidence>=60).ToList();
            var codes=candidates.Select(x=>x.Text).Distinct().ToList();
            if(codes.Count!=1)
                throw new InvalidOperationException("The printed five-digit PTW number is blurred or ambiguous. Retake the photo.");

            // Require PTW No. or equivalent in the upper section, not a random
            // five-digit date or serial elsewhere on the page.
            var top=string.Join(' ',words.Where(x=>x.Top<page.Height*.42).Select(x=>x.Text)).ToLowerInvariant();
            if(!top.Contains("ptw") && !top.Contains("permit"))
                throw new InvalidOperationException("The PTW header could not be identified.");
            return new Scan(codes[0],filename,DateTime.UtcNow);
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
