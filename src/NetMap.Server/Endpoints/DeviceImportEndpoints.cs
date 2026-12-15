using System.Security.Claims;
using NetMap.Server.Data;
using NetMap.Server.Services;

namespace NetMap.Server.Endpoints;

/// <summary>Equipamentos → Importar planilha (admin): modelo .xlsx, pré-visualização e importação.</summary>
public static class DeviceImportEndpoints
{
    private static Guid Tenant(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(Claims.Tenant)!);
    private static IResult Problem(string message) => Results.BadRequest(new { error = message });

    public static void MapDeviceImport(this WebApplication app)
    {
        var admin = app.MapGroup("/api/devices/import").RequireAuthorization("admin");

        admin.MapGet("/template", async (AppDb db, ClaimsPrincipal u) =>
            Results.File(Spreadsheet.BuildImportTemplate(await DeviceImport.CustomLabelsAsync(db, Tenant(u))),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "modelo-importar-equipamentos.xlsx"));

        // Mesmo formulário nas duas rotas: arquivo + createSites ("true"/"false").
        admin.MapPost("/preview", async (HttpRequest req, AppDb db, ClaimsPrincipal u) =>
        {
            var (table, createSites, err) = await ReadAsync(req);
            if (err is not null) return Problem(err);
            var (preview, error) = await DeviceImport.PreviewAsync(db, Tenant(u), table!, createSites);
            return error is not null ? Problem(error) : Results.Ok(preview);
        }).DisableAntiforgery();

        admin.MapPost("", async (HttpRequest req, AppDb db, ClaimsPrincipal u, StatusBroadcaster b) =>
        {
            var (table, createSites, err) = await ReadAsync(req);
            if (err is not null) return Problem(err);
            var tenantId = Tenant(u);
            var (result, error) = await DeviceImport.ImportAsync(db, tenantId, table!, createSites);
            if (error is not null) return Problem(error);
            b.RequestUpdate(tenantId);
            return Results.Ok(result);
        }).DisableAntiforgery();
    }

    private static async Task<(List<IReadOnlyList<string>>? Table, bool CreateSites, string? Error)> ReadAsync(HttpRequest req)
    {
        if (!req.HasFormContentType) return (null, false, "Envie a planilha (.xlsx ou .csv).");
        var form = await req.ReadFormAsync();
        var file = form.Files.FirstOrDefault();
        if (file is null || file.Length == 0) return (null, false, "Envie a planilha (.xlsx ou .csv).");
        if (file.Length > Spreadsheet.MaxFileBytes) return (null, false, "A planilha deve ter no máximo 5 MB.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var createSites = string.Equals(form["createSites"], "true", StringComparison.OrdinalIgnoreCase);
        try { return (Spreadsheet.Read(ms.ToArray(), file.FileName), createSites, null); }
        catch (Spreadsheet.SpreadsheetException e) { return (null, false, e.Message); }
    }
}
