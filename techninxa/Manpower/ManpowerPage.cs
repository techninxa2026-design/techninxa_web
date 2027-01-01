using System.Globalization;

namespace Techninxa.Manpower;

public sealed class ManpowerPage {
    private Dictionary<Guid,string>? workplaceCache;
    public bool Admin { get; set; }
    public bool SiteAdmin { get; set; }
    public Guid? UserId { get; set; }
    public string Tab { get; set; } = "home";
    public Guid? SelectedGroupId { get; set; }
    public Guid? SelectedTeamId { get; set; }
    public DateTime Date { get; set; } = DateTime.Today;
    public DateTime Month { get; set; } = DateTime.Today;
    public DateTime? ReportFrom { get; set; }
    public DateTime? ReportTo { get; set; }
    public MmAttendance? SelectedAttendance { get; set; }
    public int RecordsPage { get; set; } = 1;
    public bool InReportWindow(MmAttendance report) => ReportFrom is not DateTime start ||
        (!report.IsSuperseded && report.WorkDate.Date>=start.Date && report.WorkDate.Date<=(ReportTo??start).Date);
    public string Search { get; set; } = "";
    public MmSettings Policy { get; set; } = new();
    public List<MmPerson> People { get; set; } = [];
    public List<MmTeam> Teams { get; set; } = [];
    public List<MmTeamMember> TeamMembers { get; set; } = [];
    public List<MmGroup> Groups { get; set; } = [];
    public List<MmAssignment> Assignments { get; set; } = [];
    public Dictionary<(Guid Link,Guid Member),string> TeamRoles { get; set; } = [];
    public HashSet<Guid> EngineerIds { get; set; } = [];
    public List<Guid> SchedulingTeamIds { get; set; } = [];
    public bool IsEngineerProfile(MmPerson p) => !p.IsManpowerAdmin&&
        (p.RequestedRole=="engineer"||EngineerIds.Contains(p.Id)||Teams.Any(t=>t.ResponsibleEngineerId==p.Id));
    public bool IsTeamEngineer(MmPerson p) => p.IsActive&&p.DeletedAtUtc==null&&IsEngineerProfile(p);
    public bool IsWorker(MmPerson p) => p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin&&
        !IsEngineerProfile(p);
    public List<MmGroupTeam> GroupTeams { get; set; } = [];
    public Dictionary<Guid,string> ReportTeamNames { get; set; } = [];
    public string ReportTeam(Guid? id)=>id is Guid team?ReportTeamNames.GetValueOrDefault(team,"Former Team"):"Group";
    public bool CanReviewGroup(Guid group)=>!Admin&&Groups.Any(g=>g.Id==group)&&Role(group)=="engineer";
    public IEnumerable<MmComplaint> EngineerIssues=>Complaints.Where(c=>CanReviewGroup(c.GroupId)&&
        (SelectedGroupId==null||SelectedGroupId==c.GroupId)).OrderByDescending(c=>c.CreatedAtUtc);
    public IEnumerable<MmGroupTeam> TeamsInGroup(Guid groupId) =>
        GroupTeams.Where(x=>x.GroupId==groupId);
    public MmTeam? ActiveTeam => SelectedTeamId is Guid id?Teams.FirstOrDefault(t=>t.Id==id):null;
    public bool UsesTeamRooms(Guid groupId) => GroupTeams.Any(link=>link.GroupId==groupId);
    public IEnumerable<MmPerson> RoomWorkers(Guid groupId,Guid? teamId) =>
        teamId is Guid target && GroupTeams.Any(t=>t.GroupId==groupId&&t.TeamId==target)
            ? TeamMembers.Where(m=>m.TeamId==target)
                .Select(m=>People.FirstOrDefault(p=>p.Id==m.PersonId))
                .OfType<MmPerson>().Where(p=>p.IsActive&&p.DeletedAtUtc==null&&!p.IsManpowerAdmin)
                .DistinctBy(p=>p.Id)
            : Enumerable.Empty<MmPerson>();
    public string RoomRole(Guid groupId,Guid? teamId,Guid? personId) {
        if(Admin&&personId==UserId)return "admin";
        if(personId is not Guid id)return "";
        if(teamId is Guid target){
            var link=GroupTeams.FirstOrDefault(x=>x.GroupId==groupId&&x.TeamId==target);
            var member=TeamMembers.FirstOrDefault(m=>m.TeamId==target&&m.PersonId==id);
            if(link==null||member==null)return "";
            return TeamRoles.GetValueOrDefault((link.Id,member.Id))??"";
        }
        return UsesTeamRooms(groupId)?"":Assignments.FirstOrDefault(a=>a.GroupId==groupId&&a.PersonId==id)?.Role??"";
    }
    public IEnumerable<MmTeamNotice> RoomNotices(Guid groupId) =>
        SelectedTeamId is Guid teamId?TeamNotices.Where(n=>n.GroupId==groupId&&n.TeamId==teamId):[];
    public List<MmTeamNotice> TeamNotices { get; set; } = [];
    public AttendanceRoutingOptions AttendanceRouting { get; set; } = AttendanceRoutingOptions.Empty;
    public bool CanViewPo(Guid groupId)=>Admin||CanReviewGroup(groupId);
    public List<MmWorkEvent> WorkEvents { get; set; } = [];
    public List<MmWorkEventMember> WorkEventMembers { get; set; } = [];
    public IEnumerable<MmWorkEvent> RoomWorkEvents(Guid groupId) =>
        SelectedTeamId is Guid teamId ? WorkEvents
            .Where(e=>e.GroupId==groupId&&e.TeamId==teamId)
            .OrderByDescending(e=>e.StartDate).ThenByDescending(e=>e.CreatedAtUtc)
            : [];
    public IEnumerable<MmPerson> EventWorkers(Guid eventId) =>
        WorkEventMembers.Where(m=>m.WorkEventId==eventId)
            .Select(m=>People.FirstOrDefault(p=>p.Id==m.PersonId)).OfType<MmPerson>();
    public List<MmEvent> Events { get; set; } = [];
    public List<LateAttendanceItem> LateAttendanceRequests { get; set; } = [];
    public List<MmAttendance> Attendance { get; set; } = [];
    public List<MmAttendanceLine> Lines { get; set; } = [];
    public List<MmApproval> Approvals { get; set; } = [];
    public List<MmComplaint> Complaints { get; set; } = [];
    public List<MmWorkNotice> Notices { get; set; } = [];
    public List<MmWorkNoticeMember> NoticeMembers { get; set; } = [];
    public List<MmAppeal> Appeals { get; set; } = [];
    public List<MmPermanentWorker> PermanentWorkers { get; set; } = [];
    public List<MmPermanentWorkRequest> PermanentRequests { get; set; } = [];
    public bool CanManagePermanent => HasEngineerRole;
    public IEnumerable<MmPermanentWorker> TeamPermanent(Guid teamId) =>
        PermanentWorkers.Where(p=>p.TeamId==teamId);
    public List<WorkerAvailability> Availability { get; set; } = [];
    public static IReadOnlyDictionary<string,string> AppealReasons => ManpowerSchedulingService.AppealCategories;
    public IEnumerable<MmGroup> MemberAppealGroups => Groups.Where(g=>!Admin&&
        Assignments.Any(a=>a.GroupId==g.Id&&a.PersonId==UserId&&a.Role=="member"));
    public bool CanAppeal => MemberAppealGroups.Any();
    public bool CanViewAvailability => Admin||Assignments.Any(a=>a.PersonId==UserId &&
        (a.Role=="supervisor"||a.Role=="engineer") && Groups.Any(g=>g.Id==a.GroupId));
    public int PendingEngineerAppeals => Appeals.Count(a=>a.Status=="pending_engineer" &&
        !Admin&&Assignments.Any(m=>m.GroupId==a.GroupId&&m.PersonId==UserId&&m.Role=="engineer"));
    public int PendingAdminAppeals => Admin ? Appeals.Count(a=>a.Status=="pending_admin") : 0;
    public List<ManpowerNotificationInboxItem> NotificationInbox { get; set; } = [];
    public List<ManpowerNotificationSentItem> SentNotifications { get; set; } = [];
    public int UnreadNotificationCount { get; set; }
    public List<MmInventoryItem> InventoryItems { get; set; } = [];
    public List<MmInventoryMovement> InventoryMovements { get; set; } = [];
    public List<MmInventoryIssueSummary> OpenInventoryIssues { get; set; } = [];
    public List<MmInventorySupplierSummary> InventorySuppliers { get; set; } = [];
    public MmInventorySupplier? SelectedInventorySupplier { get; set; }
    public MmInventorySupplierSummary? SelectedInventorySupplierSummary { get; set; }
    public List<MmInventoryItem> SupplierInventoryItems { get; set; } = [];
    public bool InventoryArchivedView { get; set; }
    public Guid? EditInventoryItemId { get; set; }
    public string InventorySearch { get; set; } = "";
    public string SupplierSearch { get; set; } = "";
    public string SupplierStockFilter { get; set; } = "all";
    public string SupplierProductSearch { get; set; } = "";
    public string SupplierProductFilter { get; set; } = "active";
    public IEnumerable<MmInventoryItem> ActiveInventoryItems => InventoryItems.Where(item => !item.IsArchived);
    public MmInventoryItem? InventoryItem(Guid id) => InventoryItems.FirstOrDefault(item => item.Id == id);
    public List<MmPerson> PaidWorkers => People
        .Where(person => !person.IsManpowerAdmin && person.DeletedAtUtc == null &&
            ManpowerRoles.IsPaidWorkerRole(person.RequestedRole)&&!EngineerIds.Contains(person.Id))
        .OrderBy(person => person.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();
    public string Workplace(Guid personId) {
        if (workplaceCache is null) {
            workplaceCache = [];
            var noticesById = Notices.Where(notice => !string.IsNullOrWhiteSpace(notice.Company))
                .OrderByDescending(notice => notice.CreatedAtUtc).ThenByDescending(notice => notice.WorkDate)
                .ToDictionary(notice => notice.Id);
            var assignedNotices = NoticeMembers.Where(member => noticesById.ContainsKey(member.NoticeId))
                .Select(member => new { member.PersonId, Notice = noticesById[member.NoticeId] })
                .OrderByDescending(row => row.Notice.CreatedAtUtc).ThenByDescending(row => row.Notice.WorkDate);
            foreach (var row in assignedNotices) {
                if (workplaceCache.ContainsKey(row.PersonId)) continue;
                workplaceCache[row.PersonId] = string.IsNullOrWhiteSpace(row.Notice.Location)
                    ? row.Notice.Company : $"{row.Notice.Company} · {row.Notice.Location}";
            }

            var groupById = Groups.ToDictionary(group => group.Id);
            var peopleWithNotice = workplaceCache.Keys.ToHashSet();
            var peopleWithGroups = new HashSet<Guid>();
            var groupNames = new Dictionary<Guid, HashSet<string>>();
            foreach (var assignment in Assignments) {
                if (peopleWithNotice.Contains(assignment.PersonId) ||
                    !groupById.TryGetValue(assignment.GroupId, out var group)) continue;
                peopleWithGroups.Add(assignment.PersonId);
                if (!groupNames.TryGetValue(assignment.PersonId, out var names))
                    groupNames[assignment.PersonId] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                names.Add(group.Name);
            }
            foreach (var (id, names) in groupNames)
                workplaceCache[id] = string.Join(", ", names.OrderBy(name => name, StringComparer.OrdinalIgnoreCase));

            var teamById = Teams.ToDictionary(team => team.Id);
            var teamNames = new Dictionary<Guid, HashSet<string>>();
            foreach (var member in TeamMembers) {
                if (peopleWithNotice.Contains(member.PersonId) || peopleWithGroups.Contains(member.PersonId) ||
                    !teamById.TryGetValue(member.TeamId, out var team)) continue;
                if (!teamNames.TryGetValue(member.PersonId, out var names))
                    teamNames[member.PersonId] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                names.Add(team.Name);
            }
            foreach (var (id, names) in teamNames)
                workplaceCache[id] = string.Join(", ", names.OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        }
        return workplaceCache.GetValueOrDefault(personId, "Not assigned to a company yet");
    }
    public long InventoryUnitsOnHand => ActiveInventoryItems.Sum(item => (long)item.QuantityOnHand);
    public int InventoryOutOfStockCount => ActiveInventoryItems.Count(item => item.QuantityOnHand == 0);
    public string Name(Guid? id)=>id==null||id==Guid.Empty?"Cytech Administrator":People.FirstOrDefault(x=>x.Id==id)?.Name??"Former member";
    public string Role(Guid group)=>Admin?"admin":Assignments.FirstOrDefault(a=>a.GroupId==group&&a.PersonId==UserId)?.Role??"";
    public bool CanPublish(Guid group) => Admin ||
        RoomRole(group,SelectedTeamId,UserId)=="supervisor";
    public bool CanComplain(Guid group)=>!Admin&&
        RoomRole(group,SelectedTeamId,UserId)=="engineer";
    public bool CanWorkNotice=>Admin||Assignments.Any(a=>a.PersonId==UserId&&
        (a.Role=="supervisor"||a.Role=="engineer")&&Groups.Any(g=>g.Id==a.GroupId));
    public bool HasEngineerRole=>!Admin&&Assignments.Any(a=>a.PersonId==UserId&&a.Role=="engineer"&&
        Groups.Any(g=>g.Id==a.GroupId));
    public bool CanApprove(MmAttendance a)=>!Admin&&!a.IsSuperseded&&a.PublishedById!=UserId&&
        Groups.Any(g=>g.Id==a.GroupId)&&
        ManpowerAttendanceRouting.CanReview(a,UserId,CanReviewGroup(a.GroupId))&&
        !Approvals.Any(x=>x.AttendanceId==a.Id&&x.EngineerId==UserId);
    public IEnumerable<MmAttendance> Pending=>Attendance.Where(CanApprove)
        .OrderByDescending(a=>a.WorkDate).ThenByDescending(a=>a.PublishedAtUtc);
    public IEnumerable<MmAttendance> Approved=>Attendance.Where(a=>Approvals.Any(x=>x.AttendanceId==a.Id&&x.EngineerId==UserId))
        .OrderByDescending(a=>a.WorkDate);
    public IEnumerable<MmAttendanceLine> Members(MmAttendance report)=>Lines.Where(x=>x.AttendanceId==report.Id);
    public IEnumerable<MmApproval> Engineers(MmAttendance report)=>Approvals.Where(x=>x.AttendanceId==report.Id)
        .OrderBy(x=>x.ApprovedAtUtc);
    private bool RoomRecord(Guid groupId,Guid? teamId) =>
        !UsesTeamRooms(groupId)?teamId is null:
        SelectedTeamId is Guid selected && teamId==selected;
    public IEnumerable<MmAttendance> GroupReports(Guid id)=>Attendance
        .Where(a=>a.GroupId==id&&RoomRecord(id,a.TeamId)&&InReportWindow(a))
        .OrderByDescending(a=>a.WorkDate).ThenByDescending(a=>a.PublishedAtUtc);
    public IEnumerable<MmEvent> GroupEvents(Guid id)=>Events
        .Where(a=>a.GroupId==id&&RoomRecord(id,a.TeamId))
        .OrderBy(a=>a.CreatedAtUtc);
    public IEnumerable<MmComplaint> GroupComplaints(Guid id)=>Complaints
        .Where(a=>a.GroupId==id&&RoomRecord(id,a.TeamId))
        .OrderByDescending(a=>a.CreatedAtUtc);
    public IEnumerable<MmAssignment> GroupMembers(Guid id) {
        if(UsesTeamRooms(id)&&SelectedTeamId is Guid teamId &&
           GroupTeams.Any(link=>link.GroupId==id&&link.TeamId==teamId)) {
            return RoomWorkers(id,teamId).Select(p=>new MmAssignment {
                GroupId=id,PersonId=p.Id,Role=RoomRole(id,teamId,p.Id),
                AssignedOn=GroupTeams.First(l=>l.GroupId==id&&l.TeamId==teamId).AssignedOn
            }).OrderBy(a=>a.Role).ThenBy(a=>Name(a.PersonId));
        }
        return Assignments.Where(a=>a.GroupId==id)
            .OrderBy(a=>a.Role).ThenBy(a=>Name(a.PersonId));
    }
    public IEnumerable<MmPerson> AllTeamWorkers=>People.Where(p=>!Admin||TeamMembers.Any(t=>t.PersonId==p.Id));
    public IEnumerable<MmAttendance> DailyReports=>Attendance.Where(a=>!a.IsSuperseded&&
        (ReportFrom.HasValue?InReportWindow(a):a.WorkDate==Date.Date)&&
        (SelectedGroupId==null||a.GroupId==SelectedGroupId));
    public IEnumerable<MmAttendance> Records {
        get{
            var q=Search.Trim();
            return Attendance.Where(a=>InReportWindow(a)&&
                (SelectedGroupId==null||a.GroupId==SelectedGroupId)&&
                (string.IsNullOrWhiteSpace(q)||a.PermitCode.Contains(q,StringComparison.OrdinalIgnoreCase)||
                a.GroupName.Contains(q,StringComparison.OrdinalIgnoreCase)||
                ReportTeam(a.TeamId).Contains(q,StringComparison.OrdinalIgnoreCase)||
                a.WorkDate.ToString("yyyy-MM-dd").Contains(q,StringComparison.OrdinalIgnoreCase)||
                a.PublisherName.Contains(q,StringComparison.OrdinalIgnoreCase)||
                a.WorkedUnderCompany.Contains(q,StringComparison.OrdinalIgnoreCase)||
                (a.Workplace?.Contains(q,StringComparison.OrdinalIgnoreCase)??false)||
                a.ReviewEngineerName.Contains(q,StringComparison.OrdinalIgnoreCase)||
                Members(a).Any(l=>l.PersonName.Contains(q,StringComparison.OrdinalIgnoreCase))))
                .OrderByDescending(a=>a.WorkDate).ThenByDescending(a=>a.PublishedAtUtc);
        }
    }
    public string MonthKey=>Month.ToString("yyyy-MM",CultureInfo.InvariantCulture);
    public List<PayrollWorker> Payroll {
        get {
            var workers=People.Select(p=>new PayrollWorker{Person=p}).ToDictionary(p=>p.Person.Id);
            var reports=Attendance.Where(a=>!a.IsSuperseded&&a.WorkDate.Year==Month.Year&&
                a.WorkDate.Month==Month.Month&&(SelectedGroupId==null||SelectedGroupId==a.GroupId)).ToList();
            var reportIds=reports.Select(report=>report.Id).ToHashSet();
            foreach(var line in Lines.Where(line=>reportIds.Contains(line.AttendanceId)&&!workers.ContainsKey(line.PersonId))) {
                workers[line.PersonId]=new PayrollWorker {
                    Person=new MmPerson {
                        Id=line.PersonId,
                        Name=line.PersonName,
                        HourlyRate=line.RateSnapshot,
                        IsActive=false
                    },
                    AccountDeleted=true
                };
            }
            foreach(var report in reports) {
                foreach(var line in Members(report)){
                    if(!workers.TryGetValue(line.PersonId,out var w))continue;
                    var hrs=line.Present?line.Hours:0m;
                    var reg=Math.Min(hrs,8m);var ot=Math.Max(0m,hrs-8m);
                    var rate=line.RateSnapshot??w.Person.HourlyRate;
                    if(rate is null && hrs>0)w.MissingRate=true;
                    w.Rows.Add(new PayrollRow{Attendance=report,Line=line,Rate=rate,
                        RegularHours=reg,OvertimeHours=ot,
                        RegularPay=decimal.Round(reg*(rate??0m),2),
                        OvertimePay=decimal.Round(ot*(rate??0m)*report.OvertimeMultiplier,2)});
                }
            }
            return workers.Values.Where(w=>w.Rows.Count>0||IsWorker(w.Person))
                .OrderByDescending(x=>x.Gross).ThenBy(x=>x.Person.Name).ToList();
        }
    }
}
public sealed class PayrollRow {
    public MmAttendance Attendance {get;set;}=new();
    public MmAttendanceLine Line {get;set;}=new();
    public decimal? Rate {get;set;}
    public decimal RegularHours {get;set;}
    public decimal OvertimeHours {get;set;}
    public decimal RegularPay {get;set;}
    public decimal OvertimePay {get;set;}
    public decimal Gross=>RegularPay+OvertimePay;
}
public sealed class PayrollWorker {
    public MmPerson Person {get;set;}=new();
    public List<PayrollRow> Rows {get;set;}=[];
    public bool MissingRate {get;set;}
    public bool AccountDeleted {get;set;}
    public decimal RegularHours=>Rows.Sum(r=>r.RegularHours);
    public decimal OvertimeHours=>Rows.Sum(r=>r.OvertimeHours);
    public decimal RegularPay=>Rows.Sum(r=>r.RegularPay);
    public decimal OvertimePay=>Rows.Sum(r=>r.OvertimePay);
    public decimal Gross=>RegularPay+OvertimePay;
    public int Days=>Rows.Count(r=>r.Line.Hours>=8m);
}

public sealed record TeamEngineerPicker(IReadOnlyList<MmPerson> People,Guid? Selected,int ExistingCount);
