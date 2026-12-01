using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

[ApiController,Route("manpower/api")]
[Authorize(AuthenticationSchemes="Manpower")]
[AutoValidateAntiforgeryToken]
public sealed class ManpowerFinanceApiController(ApplicationDbContext db,ManpowerPdf pdf):ControllerBase
{
    private int Id=>ManpowerAccess.Id(User);
    private Task<bool> Admin(CancellationToken ct)=>ManpowerAccess.Admin(db,Id,ct);
    private static bool ValidMonth(int year,int month)=>year is >= 2020 and <= 2100&&month is >= 1 and <= 12;

    [HttpGet("admin/accounts")]
    public async Task<IActionResult> Accounts(int year,int month,int? groupId,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        if(!ValidMonth(year,month))return BadRequest(new{error="Choose a valid year and month."});
        var lines=await pdf.Payroll(year,month,groupId,ct);
        var workers=await db.MmUsers.AsNoTracking().Where(x=>!x.IsAdmin).OrderBy(x=>x.Name)
            .Select(x=>new{x.Id,x.Name,x.Username,x.HourlyRate}).ToListAsync(ct);
        var items=lines.GroupBy(x=>x.UserId).ToDictionary(g=>g.Key,g=>g.ToList());
        var result=workers.Select(w=>{
            var entries=items.TryGetValue(w.Id,out var list)?list:[];
            return new{
                w.Id,w.Name,w.Username,w.HourlyRate,
                regularHours=entries.Sum(x=>x.RegularHours),overtimeHours=entries.Sum(x=>x.OvertimeHours),
                workedHours=entries.Sum(x=>x.RegularHours+x.OvertimeHours),
                regularPay=entries.Sum(x=>x.RegularPay),overtimePay=entries.Sum(x=>x.OvertimePay),
                gross=entries.Sum(x=>x.Gross),
                shifts=entries.Select(x=>new{x.Date,x.Group,x.RegularHours,x.OvertimeHours,x.Rate,
                    x.Multiplier,x.RegularPay,x.OvertimePay,x.Gross})
            };
        }).ToList();
        return Ok(new{year,month,groupId,workers=result,
            gross=lines.Sum(x=>x.Gross),regularPay=lines.Sum(x=>x.RegularPay),
            overtimePay=lines.Sum(x=>x.OvertimePay),workedHours=lines.Sum(x=>x.RegularHours+x.OvertimeHours)});
    }

    [HttpGet("admin/reports/monthly.pdf")]
    public async Task<IActionResult> MonthlyPdf(int year,int month,int? groupId,CancellationToken ct)
    {
        if(!await Admin(ct))return Forbid();
        if(!ValidMonth(year,month))return BadRequest(new{error="Invalid month."});
        var bytes=await pdf.Monthly(year,month,groupId,ct);
        Response.Headers.CacheControl="private, no-store";
        return File(bytes,"application/pdf",$"Cytech_Payroll_{year}-{month:00}.pdf");
    }

    [HttpGet("admin/reports/daily.pdf")]
    public async Task<IActionResult> DailyPdf(DateOnly date,int? groupId,bool includePhotos=true,CancellationToken ct=default)
    {
        if(!await Admin(ct))return Forbid();
        if(date.Year is < 2020 or > 2100)return BadRequest(new{error="Invalid date."});
        try
        {
            var bytes=await pdf.Daily(date,groupId,includePhotos,ct);
            Response.Headers.CacheControl="private, no-store";
            return File(bytes,"application/pdf",$"Cytech_Attendance_{date:yyyy-MM-dd}.pdf");
        }
        catch(InvalidOperationException e){return BadRequest(new{error=e.Message});}
    }
}
