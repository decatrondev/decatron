using Decatron.Core.Interfaces;
using Decatron.Core.Models;
using Decatron.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Decatron.Tests;

/// <summary>
/// Biblioteca de sonidos F1 sobre la base: tablas, reglas de la base (un solo origen de archivo, un botón por recompensa),
/// interruptor apagado por defecto, categorías sembradas y RLS. Corre sobre decatron_schema (DECATRON_APP_CONN) y revierte.
/// </summary>
public class SoundLibraryDbTests
{
    private static string? Conn => Environment.GetEnvironmentVariable("DECATRON_APP_CONN");
    private const long Owner = -779;

    private static async Task<(NpgsqlConnection c, NpgsqlTransaction tx, DecatronDbContext db)> OpenAsync()
    {
        var c = TenantNpgsql.Create(Conn!, 1);
        await c.OpenAsync();
        if (c.Database != "decatron_schema") throw new InvalidOperationException("Base inesperada: solo decatron_schema");
        var tx = await c.BeginTransactionAsync();
        var db = new DecatronDbContext(new DbContextOptionsBuilder<DecatronDbContext>().UseNpgsql(c).Options);
        await db.Database.UseTransactionAsync(tx);
        return (c, tx, db);
    }

    [Fact(DisplayName = "Biblioteca F1: tablero completo sobre la base, apagado por defecto y aislado por tenant")]
    public async Task Flow()
    {
        if (string.IsNullOrWhiteSpace(Conn)) return;
        var (c, tx, db) = await OpenAsync();
        await using var _c = c; await using var _t = tx; await using var _d = db;

        // Categorías y ánimos sembrados (tenant 1).
        Assert.Equal(20, await db.SoundLibraryTags.CountAsync(t => t.Kind == "category"));
        Assert.Equal(8, await db.SoundLibraryTags.CountAsync(t => t.Kind == "mood"));

        // Canal nuevo: lo nuevo nace apagado.
        var ch = new SoundBoardChannel { ChannelOwnerId = Owner };
        db.SoundBoardChannels.Add(ch);
        await db.SaveChangesAsync();
        Assert.False((await db.SoundBoardChannels.AsNoTracking().SingleAsync(x => x.ChannelOwnerId == Owner)).Enabled);

        // Sonido de Decatron (archivo en disco), tablero, botón con archivo y recompensa.
        var sound = new SoundLibrarySound { Origin = "decatron", FilePath = "system-files/sounds/test.mp3", MediaType = "sound", Name = "Prueba", Category = "effects", License = "cc0", Visibility = "public" };
        db.SoundLibrarySounds.Add(sound);
        var board = new SoundBoard { ChannelOwnerId = Owner, Name = "Jugando" };
        db.SoundBoards.Add(board);
        await db.SaveChangesAsync();
        var btn = new SoundBoardButton { ChannelOwnerId = Owner, BoardId = board.Id, Name = "Prueba", Command = "prueba" };
        db.SoundBoardButtons.Add(btn);
        await db.SaveChangesAsync();
        db.SoundBoardButtonMedia.Add(new SoundBoardButtonMedia { ButtonId = btn.Id, SoundId = sound.Id, Volume = 70 });
        db.SoundBoardButtonRewards.Add(new SoundBoardButtonReward { ChannelOwnerId = Owner, ButtonId = btn.Id, BoardId = board.Id, Platform = "twitch", RewardId = "r-1", RewardTitle = "Prueba" });
        db.SoundBoardPlays.Add(new SoundBoardPlay { ChannelOwnerId = Owner, ButtonId = btn.Id, SoundId = sound.Id, ButtonName = "Prueba", Platform = "twitch", Via = "reward", Status = "played" });
        db.SoundLibraryFavorites.Add(new SoundLibraryFavorite { UserId = Owner, SoundId = sound.Id });
        db.SoundLibraryReports.Add(new SoundLibraryReport { SoundId = sound.Id, Kind = "takedown", Reason = "copyright", ClaimantName = "Dueño" });
        await db.SaveChangesAsync();

        var saved = await db.SoundBoardButtons.AsNoTracking().SingleAsync(b => b.Id == btn.Id);
        Assert.Equal(("everyone", 30, 120, true), (saved.AllowedRole, saved.CooldownS, saved.UserCooldownS, saved.Enabled));
        var savedSound = await db.SoundLibrarySounds.AsNoTracking().SingleAsync(s => s.Id == sound.Id);
        Assert.Equal(("active", false, false, 0), (savedSound.Status, savedSound.Adult, savedSound.Processed, savedSound.PlaysCount));
        Assert.Equal("private", new SoundLibrarySound().Visibility); // lo subido nace privado

        // Una recompensa dispara un solo botón POR PERFIL (Add_SoundBoard_RewardPerBoard.sql): repetida en el mismo perfil falla
        // por unicidad; en otro perfil se permite (suena el del perfil activo).
        await tx.SaveAsync("dup");
        var dupEx = await Assert.ThrowsAnyAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"insert into sound_board_button_rewards (channel_owner_id, button_id, board_id, platform, reward_id, reward_title) values ({Owner}, {btn.Id}, {board.Id}, 'twitch', 'r-1', 'Otra')"));
        Assert.Equal("23505", dupEx.SqlState);
        await tx.RollbackAsync("dup");
        var board2 = new SoundBoard { ChannelOwnerId = Owner, Name = "Charlando" };
        db.SoundBoards.Add(board2);
        await db.SaveChangesAsync();
        var btn2 = new SoundBoardButton { ChannelOwnerId = Owner, BoardId = board2.Id, Name = "Prueba 2" };
        db.SoundBoardButtons.Add(btn2);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlAsync(
            $"insert into sound_board_button_rewards (channel_owner_id, button_id, board_id, platform, reward_id, reward_title) values ({Owner}, {btn2.Id}, {board2.Id}, 'twitch', 'r-1', 'Otra')");

        // Un sonido apunta a la galería o a un archivo de disco, nunca a los dos ni a ninguno.
        await tx.SaveAsync("ck");
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(
            "insert into sound_library_sounds (origin, media_type, name) values ('user', 'sound', 'Sin archivo')"));
        await tx.RollbackAsync("ck");

        // Otro tenant no ve nada.
        await db.Database.ExecuteSqlRawAsync("select set_config('app.tenant_id', '9101', true)");
        Assert.Equal(0, await db.SoundBoardChannels.CountAsync(x => x.ChannelOwnerId == Owner));
        Assert.Equal(0, await db.SoundBoardButtons.CountAsync(x => x.ChannelOwnerId == Owner));
        Assert.Equal(0, await db.SoundLibrarySounds.CountAsync(x => x.Name == "Prueba" && x.Origin == "decatron"));
        Assert.Equal(0, await db.SoundLibraryTags.CountAsync());

        await tx.RollbackAsync();
    }
}
