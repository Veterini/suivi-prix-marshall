using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;

namespace SuiviPrix.Api;

/// <summary>Google Sheets, avec l'identité du compte de service de Cloud Run (aucune clé à stocker).</summary>
public class ClasseurGoogle(string classeurId) : IClasseur
{
    private readonly Lazy<Task<SheetsService>> _service = new(async () => new SheetsService(new BaseClientService.Initializer
    {
        HttpClientInitializer = (await GoogleCredential.GetApplicationDefaultAsync()).CreateScoped(SheetsService.Scope.Spreadsheets),
        ApplicationName = "suivi-prix",
    }));

    private async Task<Dictionary<string, int>> IdentifiantsAsync(SheetsService s)
    {
        var requete = s.Spreadsheets.Get(classeurId);
        requete.Fields = "sheets.properties(sheetId,title)";
        return (await requete.ExecuteAsync()).Sheets.ToDictionary(f => f.Properties.Title, f => f.Properties.SheetId ?? 0);
    }

    private async Task ExecuterAsync(SheetsService s, List<Request> requetes) =>
        await s.Spreadsheets.BatchUpdate(new BatchUpdateSpreadsheetRequest { Requests = requetes }, classeurId).ExecuteAsync();

    public async Task CreerOngletsAsync(IReadOnlyCollection<string> onglets)
    {
        var s = await _service.Value;
        var existants = await IdentifiantsAsync(s);
        var requetes = onglets.Where(o => !existants.ContainsKey(o)).Select(o => new Request
        {
            AddSheet = new AddSheetRequest
            {
                Properties = new SheetProperties { Title = o, GridProperties = new GridProperties { FrozenRowCount = 1, RowCount = 1000, ColumnCount = 10 } },
            },
        }).ToList();
        if (requetes.Count > 0) await ExecuterAsync(s, requetes);
    }

    public async Task<IReadOnlyList<IReadOnlyList<IList<object>>>> LireAsync(IReadOnlyList<string> onglets)
    {
        var requete = (await _service.Value).Spreadsheets.Values.BatchGet(classeurId);
        requete.Ranges = onglets.Select(o => $"'{o}'!A:J").ToArray();
        requete.ValueRenderOption = SpreadsheetsResource.ValuesResource.BatchGetRequest.ValueRenderOptionEnum.UNFORMATTEDVALUE;
        var reponse = await requete.ExecuteAsync();
        return reponse.ValueRanges.Select(v => (IReadOnlyList<IList<object>>)(v.Values?.ToList() ?? [])).ToList();
    }

    public async Task AjouterAsync(string onglet, IList<IList<object>> lignes)
    {
        var requete = (await _service.Value).Spreadsheets.Values.Append(new ValueRange { Values = lignes }, classeurId, $"'{onglet}'!A1");
        // RAW : un texte commençant par « = » reste du texte et n'est jamais évalué comme formule.
        requete.ValueInputOption = SpreadsheetsResource.ValuesResource.AppendRequest.ValueInputOptionEnum.RAW;
        requete.InsertDataOption = SpreadsheetsResource.ValuesResource.AppendRequest.InsertDataOptionEnum.INSERTROWS;
        await requete.ExecuteAsync();
    }

    public async Task ModifierAsync(string onglet, int ligne, IList<object> valeurs)
    {
        var requete = (await _service.Value).Spreadsheets.Values.Update(new ValueRange { Values = [valeurs] }, classeurId, $"'{onglet}'!A{ligne}");
        requete.ValueInputOption = SpreadsheetsResource.ValuesResource.UpdateRequest.ValueInputOptionEnum.RAW;
        await requete.ExecuteAsync();
    }

    public async Task SupprimerAsync(IReadOnlyCollection<(string Onglet, int Ligne)> lignes)
    {
        var s = await _service.Value;
        var ids = await IdentifiantsAsync(s);
        await ExecuterAsync(s, lignes.OrderByDescending(x => x.Ligne).Select(x => new Request
        {
            DeleteDimension = new DeleteDimensionRequest
            {
                Range = new DimensionRange { SheetId = ids[x.Onglet], Dimension = "ROWS", StartIndex = x.Ligne - 1, EndIndex = x.Ligne },
            },
        }).ToList());
    }
}
