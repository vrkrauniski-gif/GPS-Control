using SQLite;
using Microsoft.Maui.Storage;

namespace GPSControl.Data;

public class LocationRecord
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public DateTime DataHora { get; set; }
    public bool Sincronizado { get; set; }
    public string? OwnerUid { get; set; }
    public string? FirestoreId { get; set; }
}

public class LocationDatabase
{
    private readonly SQLiteAsyncConnection _database;

    public LocationDatabase()
    {
        string caminho = Path.Combine(FileSystem.AppDataDirectory, "gpscontrol.db3");
        _database = new SQLiteAsyncConnection(caminho);
    }

    public async Task InicializarAsync()
    {
        await _database.CreateTableAsync<LocationRecord>();
        try
        {
            await _database.ExecuteAsync("ALTER TABLE LocationRecord ADD COLUMN OwnerUid TEXT");
        }
        catch (SQLiteException ex) when (ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
        {
            // A coluna já existe: banco atualizado.
        }

        try
        {
            await _database.ExecuteAsync("ALTER TABLE LocationRecord ADD COLUMN FirestoreId TEXT");
        }
        catch (SQLiteException ex) when (ex.Message.Contains("duplicate column", StringComparison.OrdinalIgnoreCase))
        {
            // A coluna já existe: banco atualizado.
        }

        // Gera identificadores únicos para registros criados por versões anteriores.
        var registrosAntigos = await _database.Table<LocationRecord>().ToListAsync();
        foreach (var registroAntigo in registrosAntigos)
        {
            if (string.IsNullOrWhiteSpace(registroAntigo.FirestoreId))
            {
                registroAntigo.FirestoreId = Guid.NewGuid().ToString("N");
                await _database.UpdateAsync(registroAntigo);
            }
        }
    }

    public async Task AtribuirRegistrosSemProprietarioAsync(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid)) return;
        await _database.ExecuteAsync(
            "UPDATE LocationRecord SET OwnerUid = ? WHERE OwnerUid IS NULL OR OwnerUid = ''", uid);
    }

    public async Task SalvarLocalizacaoAsync(double latitude, double longitude)
    {
        var uid = await SecureStorage.Default.GetAsync("gps_firebase_uid");
        var registro = new LocationRecord
        {
            Latitude = latitude,
            Longitude = longitude,
            DataHora = DateTime.UtcNow,
            Sincronizado = false,
            OwnerUid = uid,
            FirestoreId = Guid.NewGuid().ToString("N")
        };
        await _database.InsertAsync(registro);
    }

    public async Task<List<LocationRecord>> ObterHistoricoAsync()
    {
        return await _database.Table<LocationRecord>()
            .OrderByDescending(x => x.DataHora).ToListAsync();
    }

    public async Task<List<LocationRecord>> ObterPendentesAsync(string uid)
    {
        return await _database.Table<LocationRecord>()
            .Where(x => !x.Sincronizado && x.OwnerUid == uid)
            .OrderBy(x => x.Id)
            .ToListAsync();
    }

    public async Task MarcarComoSincronizadoAsync(int id)
    {
        var registro = await _database.Table<LocationRecord>()
            .Where(x => x.Id == id).FirstOrDefaultAsync();
        if (registro != null)
        {
            registro.Sincronizado = true;
            await _database.UpdateAsync(registro);
        }
    }

    public async Task LimparHistoricoAntigoAsync()
    {
        var limite = DateTime.UtcNow.AddDays(-30);
        var antigos = await _database.Table<LocationRecord>()
            .Where(x => x.DataHora < limite).ToListAsync();
        foreach (var registro in antigos)
            await _database.DeleteAsync(registro);
    }
}