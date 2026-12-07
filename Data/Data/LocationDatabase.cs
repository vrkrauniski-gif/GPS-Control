using SQLite;

namespace GPSControl.Data;

public class LocationRecord
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public DateTime DataHora { get; set; }
    public bool Sincronizado { get; set; }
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
    }

    public async Task SalvarLocalizacaoAsync(double latitude, double longitude)
    {
        var registro = new LocationRecord
        {
            Latitude = latitude,
            Longitude = longitude,
            DataHora = DateTime.UtcNow,
            Sincronizado = false
        };
        await _database.InsertAsync(registro);
    }

    public async Task<List<LocationRecord>> ObterHistoricoAsync()
    {
        return await _database.Table<LocationRecord>()
            .OrderByDescending(x => x.DataHora).ToListAsync();
    }

    public async Task<List<LocationRecord>> ObterPendentesAsync()
    {
        return await _database.Table<LocationRecord>()
            .Where(x => !x.Sincronizado)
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