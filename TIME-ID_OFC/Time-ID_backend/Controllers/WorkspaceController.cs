using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using TimeId.Operations;

[ApiController, Authorize, Route("api/workspace")]
public class WorkspaceController(DataStore store, EmployeeService employees, DepartmentService departments) : ControllerBase
{
    private Guid ActorId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static Staff StaffById(Database db, Guid id) => db.Employees.FirstOrDefault(e => e.Id == id) ?? throw new DomainError(404, "Funcionário não encontrado.");
    private static void Own(Account actor, Guid employeeId)
    {
        if (actor.Role != "Administrador" && actor.EmployeeId != employeeId) throw new DomainError(403, "Você só pode acessar seus próprios registros.");
    }
    private static void Require(bool valid, string message) { if (!valid) throw new DomainError(400, message); }

    [HttpGet]
    public IActionResult Load() => Ok(store.Read(db =>
    {
        var actor = DataStore.Actor(db, ActorId);
        bool admin = actor.Role == "Administrador";
        var staff = db.Employees.Where(e => admin || e.Id == actor.EmployeeId).ToList();
        var ids = staff.Select(e => e.Id).ToHashSet();
        var activeToday = db.Punches.Where(p => ids.Contains(p.EmployeeId) && DataStore.Date(p.At) == DataStore.Today)
            .GroupBy(p => p.EmployeeId).Where(g => g.Count() % 2 == 1).Select(g => g.Key).ToHashSet();
        return new
        {
            employees = staff,
            departments = db.Departments,
            punches = db.Punches.Where(p => ids.Contains(p.EmployeeId)).OrderByDescending(p => p.At),
            liveLocations = db.LiveLocations.Where(x => activeToday.Contains(x.EmployeeId)),
            vacations = db.Vacations.Where(v => ids.Contains(v.EmployeeId)),
            holidays = db.Holidays.OrderBy(h => h.Date),
            settings = admin ? db.Settings : new Company { Name = db.Settings.Name },
            preferences = new { actor.Theme, actor.Notifications },
            employeeId = actor.EmployeeId,
            twoFactorEnabled = actor.TwoFactorSecret is not null,
            audit = db.Audit.Where(a => admin || a.ActorId == actor.Id).OrderByDescending(a => a.At).Take(100),
            today = DataStore.Today,
            stats = new { total = staff.Count, active = staff.Count(e => e.Active), inactive = staff.Count(e => !e.Active), departments = db.Departments.Count,
                birthdays = staff.Count(e => e.Active && e.BirthDate.Month == DataStore.Today.Month && e.BirthDate.Day == DataStore.Today.Day),
                present = db.Punches.Where(p => ids.Contains(p.EmployeeId) && DataStore.Date(p.At) == DataStore.Today).Select(p => p.EmployeeId).Distinct().Count() }
        };
    }));

    [HttpPost("employees")]
    public IActionResult CreateStaff(StaffInput input) => Ok(employees.Save(ActorId, input, null));
    [HttpPut("employees/{id:guid}")]
    public IActionResult UpdateStaff(Guid id, StaffInput input) => Ok(employees.Save(ActorId, input, id));
    [HttpDelete("employees/{id:guid}")]
    public IActionResult DeleteStaff(Guid id) { employees.Delete(ActorId, id); return Ok(new { deleted = true }); }
    [HttpPost("departments")]
    public IActionResult CreateTeam(Team input) => Ok(departments.Save(ActorId, input, null));
    [HttpPut("departments/{id:guid}")]
    public IActionResult UpdateTeam(Guid id, Team input) => Ok(departments.Save(ActorId, input, id));
    [HttpDelete("departments/{id:guid}")]
    public IActionResult DeleteTeam(Guid id) { departments.Delete(ActorId, id); return Ok(new { deleted = true }); }
    [HttpPost("live-location")]
    public IActionResult UpdateLiveLocation(TimeId.DTOs.Geolocation.LiveLocationInput input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId);
        Require(actor.EmployeeId == input.EmployeeId, "A localização só pode ser enviada pela conta vinculada ao próprio colaborador.");
        var staff = StaffById(db, input.EmployeeId);
        Require(staff.Active, "Funcionário inativo não pode atualizar a localização.");
        var todayPunches = db.Punches.Where(p => p.EmployeeId == staff.Id && DataStore.Date(p.At) == DataStore.Today).OrderBy(p => p.At).ToList();
        Require(todayPunches.Count > 0 && todayPunches.Count % 2 == 1, "O expediente não está iniciado.");
        TimeId.Services.GeolocationValidationService.ValidateCoordinates(input.Latitude, input.Longitude);
        Require(input.AccuracyMeters is double accuracy && double.IsFinite(accuracy) && accuracy >= 0, "Precisão da localização inválida.");
        var location = db.LiveLocations.FirstOrDefault(x => x.EmployeeId == staff.Id);
        if (location is null) { location = new EmployeeLiveLocation { EmployeeId = staff.Id }; db.LiveLocations.Add(location); }
        location.Latitude = input.Latitude!.Value; location.Longitude = input.Longitude!.Value;
        location.AccuracyMeters = input.AccuracyMeters!.Value; location.UpdatedAt = DateTimeOffset.UtcNow;
        return location;
    }));
    [HttpPost("punches")]
    public IActionResult RegisterPunch(PunchInput input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); Own(actor, input.EmployeeId);
        var staff = StaffById(db, input.EmployeeId); Require(staff.Active, "Funcionário inativo não pode registrar ponto.");
        Require(!db.Vacations.Any(v => v.EmployeeId == staff.Id && v.Status == "Aprovada" && v.Start <= DataStore.Today && v.End >= DataStore.Today), "Funcionário está em férias aprovadas.");
        var day = db.Punches.Where(p => p.EmployeeId == staff.Id && DataStore.Date(p.At) == DataStore.Today).OrderBy(p => p.At).ToList();
        var now = DateTimeOffset.UtcNow;
        var domainEmployee = ToVacationEmployee(staff, db);
        var history = db.Punches.Where(p => p.EmployeeId == staff.Id).OrderBy(p => p.At)
            .Select(p => TimeRecord.Reconstitute(domainEmployee, p.Id, LocalPunchTime(p.At), PunchType(p.Kind))).ToList();
        TimeRecord nextRecord;
        try
        {
            nextRecord = TimeRecord.Register(domainEmployee, LocalPunchTime(now),
                NextPunchType(day.Count), history);
        }
        catch (InvalidOperationException error)
        {
            throw new DomainError(400, error.Message);
        }
        var geolocation = TimeId.Services.PunchGeolocationService.Capture(db, staff, input, now);
        var punch = new Punch { EmployeeId = staff.Id, Kind = PunchKind(nextRecord.Type), At = now, Source = "App", Geolocation = geolocation };
        if (punch.Kind == "Entrada")
        {
            db.LiveLocations.RemoveAll(x => x.EmployeeId == staff.Id);
            if (actor.EmployeeId == staff.Id && input.Location is { Latitude: double latitude, Longitude: double longitude, AccuracyMeters: double accuracy })
                db.LiveLocations.Add(new EmployeeLiveLocation { EmployeeId = staff.Id, Latitude = latitude, Longitude = longitude, AccuracyMeters = accuracy, UpdatedAt = now });
        }
        if (punch.Kind == "Saída") db.LiveLocations.RemoveAll(x => x.EmployeeId == staff.Id);
        db.Punches.Add(punch); DataStore.Log(db, actor, "Registrou", "Ponto", $"{staff.Name}: {punch.Kind}"); return punch;
    }));

    private static DateTime LocalPunchTime(DateTimeOffset at) =>
        TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo")).DateTime;

    private static TimeRecordType PunchType(string kind) => kind switch
    {
        "Entrada" => TimeRecordType.Entry,
        "Início do intervalo" => TimeRecordType.BreakStart,
        "Retorno do intervalo" => TimeRecordType.BreakEnd,
        "Saída" => TimeRecordType.Exit,
        _ => throw new DomainError(400, "Tipo de marcação persistido inválido.")
    };

    private static TimeRecordType NextPunchType(int count) => count switch
    {
        0 => TimeRecordType.Entry,
        1 => TimeRecordType.BreakStart,
        2 => TimeRecordType.BreakEnd,
        3 => TimeRecordType.Exit,
        _ => throw new DomainError(400, "A jornada de hoje já foi encerrada.")
    };

    private static string PunchKind(TimeRecordType type) => type switch
    {
        TimeRecordType.Entry => "Entrada",
        TimeRecordType.BreakStart => "Início do intervalo",
        TimeRecordType.BreakEnd => "Retorno do intervalo",
        TimeRecordType.Exit => "Saída",
        _ => throw new DomainError(400, "Tipo de marcação inválido.")
    };
    [HttpPost("punches/{id:guid}/location-review")]
    public IActionResult ReviewPunchLocation(Guid id, TimeId.DTOs.Geolocation.ReviewPunchLocationRequest input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId);
        var punch = db.Punches.FirstOrDefault(p => p.Id == id) ?? throw new DomainError(404, "Marcação não encontrada.");
        TimeId.Services.GeolocationAccess.Require(TimeId.Services.GeolocationAccess.CanReview(db, actor, punch.EmployeeId));
        var location = punch.Geolocation ?? throw new DomainError(400, "Marcação sem dados de geolocalização.");
        Require(location.ReviewStatus == "Pendente", "A localização não possui análise pendente.");
        Require(input.Decision is "Aceita" or "Recusada", "Decisão inválida.");
        Require(!string.IsNullOrWhiteSpace(input.Reason) && input.Reason.Trim().Length >= 5 && input.Reason.Length <= 500, "Informe o motivo da análise entre 5 e 500 caracteres.");
        location.ReviewStatus = input.Decision; location.ReviewReason = input.Reason.Trim();
        location.ReviewedBy = actor.Id; location.ReviewedAt = DateTimeOffset.UtcNow;
        DataStore.Log(db, actor, "Analisou localização", "Ponto", $"{id}: {input.Decision}");
        return punch;
    }));

    [HttpPut("punches/{id:guid}")]
    public IActionResult CorrectPunch(Guid id, PunchCorrection input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); DataStore.Admin(actor);
        var punch = db.Punches.FirstOrDefault(p => p.Id == id) ?? throw new DomainError(404, "Marcação não encontrada.");
        Require(input.Reason.Trim().Length >= 5, "Informe a justificativa da correção.");
        Require(input.At <= DateTimeOffset.UtcNow && DataStore.Date(input.At) == DataStore.Date(punch.At), "Mantenha a data original e não use um horário futuro.");
        var siblings = db.Punches.Where(p => p.EmployeeId == punch.EmployeeId && DataStore.Date(p.At) == DataStore.Date(punch.At)).OrderBy(p => p.At).ToList();
        int index = siblings.FindIndex(p => p.Id == id);
        Require((index == 0 || siblings[index - 1].At < input.At) && (index == siblings.Count - 1 || siblings[index + 1].At > input.At), "A correção deve respeitar a sequência das marcações.");
        var old = punch.At; punch.At = input.At; punch.Correction = input.Reason.Trim();
        DataStore.Log(db, actor, "Corrigiu", "Ponto", $"{id}: {old:O} → {punch.At:O}. Motivo: {punch.Correction}"); return punch;
    }));
    [HttpDelete("punches/{id:guid}")]
    public IActionResult DeletePunch(Guid id, [FromQuery] string reason) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); DataStore.Admin(actor);
        var punch = db.Punches.FirstOrDefault(p => p.Id == id) ?? throw new DomainError(404, "Marcação não encontrada.");
        Require(!string.IsNullOrWhiteSpace(reason) && reason.Trim().Length >= 5 && reason.Length <= 500, "Informe uma justificativa entre 5 e 500 caracteres.");
        Require(!db.Punches.Any(p => p.EmployeeId == punch.EmployeeId && DataStore.Date(p.At) == DataStore.Date(punch.At) && p.At > punch.At), "Exclua apenas a última marcação do dia para preservar a sequência.");
        db.Punches.Remove(punch); DataStore.Log(db, actor, "Excluiu", "Ponto", $"{id}: {punch.At:O}. Motivo: {reason.Trim()}"); return new { deleted = true };
    }));
    [HttpPost("vacations")]
    public IActionResult CreateLeave(Leave input) => Ok(store.Write(db => SaveLeave(db, input, null)));
    [HttpPut("vacations/{id:guid}")]
    public IActionResult UpdateLeave(Guid id, Leave input) => Ok(store.Write(db => SaveLeave(db, input, id)));
    private Leave SaveLeave(Database db, Leave input, Guid? id)
    {
        var actor = DataStore.Actor(db, ActorId); Own(actor, input.EmployeeId);
        var staff = StaffById(db, input.EmployeeId); Require(staff.Active, "Funcionário inativo.");
        Require(input.Status is "Solicitada" or "Aprovada" or "Recusada", "Status inválido.");
        var leave = id is null ? new Leave() : db.Vacations.FirstOrDefault(v => v.Id == id) ?? throw new DomainError(404, "Férias não encontradas.");
        if (id is not null) Own(actor, leave.EmployeeId);
        if (actor.Role != "Administrador") Require(input.Status == "Solicitada" && leave.Status == "Solicitada", "Somente administradores podem decidir ou alterar férias já analisadas.");
        Require(id is null || leave.EmployeeId == input.EmployeeId, "A solicitação não pode ser transferida para outro funcionário.");
        Require(input.Start >= new DateOnly(2000, 1, 1), "Informe uma data de início válida.");

        var employee = ToVacationEmployee(staff, db);
        var existing = db.Vacations.Where(v => v.Id != leave.Id)
            .Select(v => ToDomainVacation(v, db)).ToList();
        Vacation vacation;
        if (id is null)
        {
            // Uma solicitação criada já como recusada não reserva o período; aprovações
            // e solicitações pendentes continuam protegidas contra sobreposição.
            vacation = GuardVacation(() => Vacation.Request(employee, input.Start.ToDateTime(TimeOnly.MinValue),
                input.End.ToDateTime(TimeOnly.MinValue), input.Status == "Recusada" ? Array.Empty<Vacation>() : existing));
        }
        else
        {
            VacationStatus oldStatus = DomainStatus(leave.Status);
            bool periodChanged = leave.Start != input.Start || leave.End != input.End;
            Require(oldStatus == VacationStatus.Requested || (!periodChanged && input.Status == leave.Status),
                "Férias já analisadas não podem ter período ou decisão alterados.");
            vacation = Vacation.Reconstitute(leave.Id, employee,
                leave.Start.ToDateTime(TimeOnly.MinValue), leave.End.ToDateTime(TimeOnly.MinValue), oldStatus, DateTime.UtcNow);
            if (periodChanged)
                GuardVacation(() => { vacation.Reschedule(input.Start.ToDateTime(TimeOnly.MinValue), input.End.ToDateTime(TimeOnly.MinValue), existing); return true; });
        }

        if (vacation.Status == VacationStatus.Requested && input.Status is "Aprovada" or "Recusada")
            GuardVacation(() => { VacationDecisions.ForStatus(input.Status).Apply(vacation, existing); return true; });

        Require(GuardVacation(vacation.GetTotalDays) is >= 1 and <= 14, "As férias devem ter de 1 a 14 dias corridos.");
        leave.EmployeeId = input.EmployeeId; leave.Start = input.Start; leave.End = input.End;
        leave.Status = vacation.Status switch { VacationStatus.Approved => "Aprovada", VacationStatus.Rejected => "Recusada", _ => "Solicitada" };
        leave.Notes = (input.Notes ?? "").Trim();
        if (id is null) db.Vacations.Add(leave);
        DataStore.Log(db, actor, id is null ? "Solicitou" : "Editou", "Férias", $"{staff.Name}: {leave.Start} a {leave.End} — {leave.Status}"); return leave;
    }

    private static Employee ToVacationEmployee(Staff staff, Database db)
    {
        Team team = db.Departments.FirstOrDefault(d => d.Id == staff.DepartmentId) ?? new Team { Id = staff.DepartmentId, Name = "Departamento" };
        var department = new Department { Id = team.Id, Name = team.Name, Description = team.Description };
        var position = new Position { Name = string.IsNullOrWhiteSpace(staff.Position) ? "Cargo" : staff.Position };
        return new Employee
        {
            Id = staff.Id,
            Email = staff.Email,
            Phone = staff.Phone,
            RegistrationNumber = staff.Registration,
            FullName = staff.Name,
            CPF = staff.Cpf,
            BirthDate = staff.BirthDate.ToDateTime(TimeOnly.MinValue),
            HireDate = staff.HireDate.ToDateTime(TimeOnly.MinValue),
            DepartmentId = department.Id,
            Department = department,
            Position = position
        };
    }

    private static Vacation ToDomainVacation(Leave leave, Database db)
    {
        Staff employee = StaffById(db, leave.EmployeeId);
        return Vacation.Reconstitute(leave.Id, ToVacationEmployee(employee, db),
            leave.Start.ToDateTime(TimeOnly.MinValue), leave.End.ToDateTime(TimeOnly.MinValue),
            DomainStatus(leave.Status), DateTime.UtcNow);
    }

    private static VacationStatus DomainStatus(string status) => status switch
    {
        "Solicitada" => VacationStatus.Requested,
        "Aprovada" => VacationStatus.Approved,
        "Recusada" => VacationStatus.Rejected,
        _ => throw new DomainError(400, "Status de férias persistido inválido.")
    };

    private static T GuardVacation<T>(Func<T> action)
    {
        try { return action(); }
        catch (ArgumentException error) { throw new DomainError(400, error.Message); }
        catch (InvalidOperationException error) { throw new DomainError(400, error.Message); }
    }
    [HttpDelete("vacations/{id:guid}")]
    public IActionResult DeleteLeave(Guid id) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId);
        var leave = db.Vacations.FirstOrDefault(v => v.Id == id) ?? throw new DomainError(404, "Férias não encontradas.");
        Own(actor, leave.EmployeeId); Require(actor.Role == "Administrador" || leave.Status == "Solicitada", "Apenas solicitações pendentes podem ser canceladas pelo usuário.");
        db.Vacations.Remove(leave); DataStore.Log(db, actor, "Excluiu", "Férias", id.ToString()); return new { deleted = true };
    }));
    [HttpPost("holidays")]
    public IActionResult CreateHoliday(DayOff input) => Ok(store.Write(db => SaveHoliday(db, input, null)));
    [HttpPut("holidays/{id:guid}")]
    public IActionResult UpdateHoliday(Guid id, DayOff input) => Ok(store.Write(db => SaveHoliday(db, input, id)));
    private DayOff SaveHoliday(Database db, DayOff input, Guid? id)
    {
        var actor = DataStore.Actor(db, ActorId); DataStore.Admin(actor);
        var holiday = id is null ? new DayOff() : db.Holidays.FirstOrDefault(h => h.Id == id) ?? throw new DomainError(404, "Feriado não encontrado.");
        Require(input.Date.Year >= 2000 && input.Date.Year <= 2100 && input.Name.Trim().Length > 0, "Informe nome e data válidos.");
        Require(!db.Holidays.Any(h => h.Id != holiday.Id && h.Date == input.Date && h.Name.Equals(input.Name.Trim(), StringComparison.OrdinalIgnoreCase)), "Feriado já cadastrado.");
        Require(input.Scope is "Nacional" or "Estadual" or "Municipal" or "Empresa", "Abrangência inválida.");
        holiday.Name = input.Name.Trim(); holiday.Date = input.Date; holiday.Scope = input.Scope;
        if (id is null) db.Holidays.Add(holiday);
        DataStore.Log(db, actor, id is null ? "Criou" : "Editou", "Feriado", holiday.Name); return holiday;
    }
    [HttpDelete("holidays/{id:guid}")]
    public IActionResult DeleteHoliday(Guid id) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); DataStore.Admin(actor);
        var holiday = db.Holidays.FirstOrDefault(h => h.Id == id) ?? throw new DomainError(404, "Feriado não encontrado.");
        db.Holidays.Remove(holiday); DataStore.Log(db, actor, "Excluiu", "Feriado", holiday.Name); return new { deleted = true };
    }));
    [HttpPut("settings")]
    public IActionResult SaveSettings(Company input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); DataStore.Admin(actor); Require(input.Name.Trim().Length > 0, "Informe o nome da empresa.");
        db.Settings = input; DataStore.Log(db, actor, "Editou", "Empresa", input.Name); return input;
    }));
    [HttpPut("preferences")]
    public IActionResult SavePreferences(Preferences input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); Require(input.Theme is "claro" or "escuro", "Tema inválido."); actor.Theme = input.Theme; actor.Notifications = input.Notifications; return input;
    }));
    [HttpPut("password")]
    public IActionResult Password(PasswordChange input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); var hasher = new PasswordHasher<Account>();
        Require(hasher.VerifyHashedPassword(actor, actor.PasswordHash, input.CurrentPassword) != PasswordVerificationResult.Failed, "Senha atual incorreta.");
        Require(input.NewPassword != input.CurrentPassword, "Escolha uma senha diferente da atual.");
        actor.PasswordHash = hasher.HashPassword(actor, input.NewPassword); actor.SecurityStamp = Guid.NewGuid().ToString();
        DataStore.Log(db, actor, "Alterou", "Senha", "Senha alterada; sessões invalidadas."); return new { changed = true };
    }));
    private static void CheckPassword(Account actor, string password)
    {
        Require(new PasswordHasher<Account>().VerifyHashedPassword(actor, actor.PasswordHash, password) != PasswordVerificationResult.Failed, "Senha atual incorreta.");
    }
    [HttpPost("two-factor/setup")]
    public IActionResult SetupTwoFactor(TwoFactorInput input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); CheckPassword(actor, input.Password);
        Require(actor.TwoFactorSecret is null, "A autenticação em dois fatores já está ativa.");
        actor.PendingTwoFactorSecret = TwoFactor.NewSecret();
        return new { secret = actor.PendingTwoFactorSecret };
    }));
    [HttpPost("two-factor/enable")]
    public IActionResult EnableTwoFactor(TwoFactorInput input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); CheckPassword(actor, input.Password);
        Require(actor.TwoFactorSecret is null && actor.PendingTwoFactorSecret is not null && TwoFactor.Verify(actor.PendingTwoFactorSecret, input.Code), "Código inválido. Confira o autenticador.");
        actor.TwoFactorSecret = actor.PendingTwoFactorSecret; actor.PendingTwoFactorSecret = null;
        var codes = Enumerable.Range(0, 8).Select(_ => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8))).ToArray();
        actor.RecoveryHashes = codes.Select(TwoFactor.RecoveryHash).ToList();
        DataStore.Log(db, actor, "Ativou", "Dois fatores", "Autenticação TOTP ativada.");
        return new { recoveryCodes = codes };
    }));
    [HttpPost("two-factor/disable")]
    public IActionResult DisableTwoFactor(TwoFactorInput input) => Ok(store.Write(db =>
    {
        var actor = DataStore.Actor(db, ActorId); CheckPassword(actor, input.Password);
        Require(actor.TwoFactorSecret is not null && TwoFactor.VerifyAccount(actor, input.Code), "Informe um código válido do autenticador ou de recuperação.");
        actor.TwoFactorSecret = null; actor.PendingTwoFactorSecret = null; actor.RecoveryHashes.Clear();
        DataStore.Log(db, actor, "Desativou", "Dois fatores", "Autenticação TOTP desativada."); return new { disabled = true };
    }));
    [HttpGet("backup")]
    public IActionResult Backup()
    {
        var snapshot = store.Write(db => { var actor = DataStore.Actor(db, ActorId); DataStore.Admin(actor); DataStore.Log(db, actor, "Exportou", "Backup", "Cópia completa dos dados locais."); return db; });
        return File(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(snapshot, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { WriteIndented = true }), "application/json", $"timeid-backup-{DataStore.Today}.json");
    }
    [HttpGet("reports")]
    public IActionResult Report([FromQuery] string type, [FromQuery] DateOnly start, [FromQuery] DateOnly end, [FromQuery] bool csv = false, [FromQuery] string? fields = null)
    {
        var report = store.Read(db =>
        {
            var actor = DataStore.Actor(db, ActorId); DataStore.Admin(actor);
            Require(start.Year >= 2000 && end >= start && end.DayNumber - start.DayNumber <= 3660, "Informe um período válido de até dez anos.");
            string Department(Guid id) => db.Departments.FirstOrDefault(d => d.Id == id)?.Name ?? "—";
            string Employee(Guid id) => db.Employees.FirstOrDefault(e => e.Id == id)?.Name ?? "Removido";
            string[] columns; IEnumerable<string[]> rows;
            switch (type)
            {
                case "custom":
                case "employees":
                    columns = new[] { "Matrícula", "Nome", "Departamento", "Cargo", "Admissão", "Status" };
                    rows = db.Employees.Where(e => e.HireDate >= start && e.HireDate <= end).Select(e => new[] { e.Registration, e.Name, Department(e.DepartmentId), e.Position, e.HireDate.ToString("dd/MM/yyyy"), e.Active ? "Ativo" : "Inativo" }); break;
                case "departments":
                    columns = new[] { "Departamento", "Líder", "Funcionários", "Ativos" };
                    rows = db.Departments.Select(d => new[] { d.Name, d.LeaderId is Guid leader ? Employee(leader) : "—", db.Employees.Count(e => e.DepartmentId == d.Id).ToString(), db.Employees.Count(e => e.DepartmentId == d.Id && e.Active).ToString() }); break;
                case "vacations":
                    columns = new[] { "Funcionário", "Início", "Fim", "Dias", "Status" };
                    rows = db.Vacations.Where(v => v.Start <= end && v.End >= start).Select(v => new[] { Employee(v.EmployeeId), v.Start.ToString("dd/MM/yyyy"), v.End.ToString("dd/MM/yyyy"), (v.End.DayNumber - v.Start.DayNumber + 1).ToString(), v.Status }); break;
                case "holidays":
                    columns = new[] { "Feriado", "Data", "Abrangência" };
                    rows = db.Holidays.Where(h => h.Date >= start && h.Date <= end).Select(h => new[] { h.Name, h.Date.ToString("dd/MM/yyyy"), h.Scope }); break;
                case "punches":
                    columns = new[] { "Funcionário", "Data", "Marcação", "Horário", "Justificativa" };
                    rows = db.Punches.Where(p => DataStore.Date(p.At) >= start && DataStore.Date(p.At) <= end).OrderBy(p => p.At).Select(p => new[] { Employee(p.EmployeeId), DataStore.Date(p.At).ToString("dd/MM/yyyy"), p.Kind, p.At.ToOffset(TimeSpan.FromHours(-3)).ToString("HH:mm:ss"), p.Correction ?? "" }); break;
                default: throw new DomainError(400, "Tipo de relatório inválido.");
            }
            if (type == "custom")
            {
                var selected = (fields ?? "0,1,2,3,4,5").Split(',');
                Require(selected.Length is > 0 and <= 6 && selected.All(s => int.TryParse(s, out int i) && i >= 0 && i < columns.Length), "Selecione colunas válidas.");
                var indexes = selected.Select(int.Parse).Distinct().ToArray();
                columns = indexes.Select(i => columns[i]).ToArray();
                rows = rows.Select(row => indexes.Select(i => row[i]).ToArray());
            }
            return new { columns, rows = rows.ToArray() };
        });
        if (!csv) return Ok(report);
        // Protege planilhas contra fórmulas injetadas em campos de texto.
        string Escape(string value) { if (value.TrimStart().StartsWith('=') || value.TrimStart().StartsWith('+') || value.TrimStart().StartsWith('-') || value.TrimStart().StartsWith('@')) value = "'" + value; return "\"" + value.Replace("\"", "\"\"") + "\""; }
        var text = string.Join(";", report.columns.Select(Escape)) + "\r\n" + string.Join("\r\n", report.rows.Select(r => string.Join(";", r.Select(Escape))));
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray(), "text/csv; charset=utf-8", $"timeid-{type}-{start}-{end}.csv");
    }
}
