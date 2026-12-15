using Microsoft.EntityFrameworkCore;
using TaxiDispatch.Api.Data;

namespace TaxiDispatch.Api.Services;

/// <summary>
/// Installation data (user's choice: one shared code base for every taxi company, the data per installation):
/// SQL files in <c>SeedData/&lt;Seed:Dataset&gt;/</c> (e.g. metro), run once each in file-name order at startup and
/// recorded in <c>seed_files</c>. Empty / "none" = nothing is loaded (enter the data in admin).
/// A file whose first line is <c>-- needs-user</c> (companies, drivers, ... need a created_by) waits until a user exists:
/// on a new installation create the first admin, then restart the API.
/// A failing file is rolled back and logged; the API still starts and tries it again on the next start.
/// </summary>
public static class SeedData
{
    public const string NeedsUser = "-- needs-user";

    public static void Apply(TaxiDbContext db, IConfiguration config, ILogger logger)
    {
        var name = config["Seed:Dataset"]?.Trim();
        if (string.IsNullOrEmpty(name) || name.Equals("none", StringComparison.OrdinalIgnoreCase)) return;
        if (name.IndexOfAny(['/', '\\', '.']) >= 0) throw new InvalidOperationException($"Seed:Dataset '{name}' is not a folder name.");
        var dir = Path.Combine(AppContext.BaseDirectory, "SeedData", name);
        if (!Directory.Exists(dir))
        {
            logger.LogWarning("Seed data set {Name} not found in {Dir}", name, dir);
            return;
        }

        db.Database.OpenConnection();
        try
        {
            var conn = db.Database.GetDbConnection();
            var done = new HashSet<string>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT to_regclass('seed_files') IS NOT NULL";
                if (cmd.ExecuteScalar() is not true)
                {
                    logger.LogWarning("Seed data set {Name} not loaded: the database has no seed_files table (apply the migrations first)", name);
                    return;
                }
                cmd.CommandText = "SELECT name FROM seed_files";
                using var r = cmd.ExecuteReader();
                while (r.Read()) done.Add(r.GetString(0));
            }
            // Seed:UserFiles false = never the "needs-user" files (tests: several test servers share one database)
            var userFiles = config.GetValue("Seed:UserFiles", true);
            var hasUser = userFiles && db.Users.Any();

            foreach (var file in Directory.GetFiles(dir, "*.sql").OrderBy(Path.GetFileName, StringComparer.Ordinal))
            {
                var key = $"{name}/{Path.GetFileName(file)}";
                if (done.Contains(key)) continue;
                var sql = File.ReadAllText(file);
                if (sql.StartsWith(NeedsUser, StringComparison.Ordinal) && !hasUser)
                {
                    if (!userFiles) continue;
                    logger.LogInformation("Seed file {File} waits for the first user (restart the API after creating it)", key);
                    continue;
                }
                using var tx = conn.BeginTransaction();
                try
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandTimeout = 600;
                        cmd.CommandText = sql; // plain ADO: no {0} placeholder handling, the files are run as written
                        cmd.ExecuteNonQuery();
                    }
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = "INSERT INTO seed_files (name) VALUES (@n)";
                        var p = cmd.CreateParameter();
                        p.ParameterName = "n";
                        p.Value = key;
                        cmd.Parameters.Add(p);
                        cmd.ExecuteNonQuery();
                    }
                    tx.Commit();
                    logger.LogInformation("Seed file {File} loaded", key);
                }
                catch (Exception e)
                {
                    tx.Rollback();
                    logger.LogError(e, "Seed file {File} failed and was rolled back", key);
                }
            }
        }
        finally
        {
            db.Database.CloseConnection();
        }
    }
}
