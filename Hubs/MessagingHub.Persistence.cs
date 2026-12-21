using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PericonAPI.Data;
using PericonAPI.Models;

namespace PericonAPI.Hubs
{
    public partial class MessagingHub
    {
        private static System.Threading.Timer? _snapshotTimer;
        private static readonly SemaphoreSlim _snapshotLock = new SemaphoreSlim(1, 1);
        private static DateTime _lastSnapshotRestoreUtc = DateTime.MinValue;
        private static bool _isShuttingDown = false;

        private static readonly JsonSerializerOptions _snapshotJsonOptions = new JsonSerializerOptions
        {
            IncludeFields = true,
            ReferenceHandler = ReferenceHandler.IgnoreCycles,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            WriteIndented = false
        };

        private static void StartSnapshotTimer()
        {
            if (_snapshotTimer == null)
            {
                _snapshotTimer = new System.Threading.Timer(
                    async _ =>
                    {
                        if (_isShuttingDown) return;
                        await SaveActiveMatchesSnapshotAsync(isShutdown: false);
                    },
                    null,
                    TimeSpan.FromSeconds(15),
                    TimeSpan.FromSeconds(15)
                );
                Console.WriteLine("[MatchPersistence] Guardado automático de partidas activas iniciado (cada 15s).");
            }
        }

        public static async Task SaveActiveMatchesSnapshotAsync(bool isShutdown = false)
        {
            if (_staticScopeFactory == null) return;
            if (!await _snapshotLock.WaitAsync(isShutdown ? 3000 : 100)) return;

            try
            {
                if (isShutdown) _isShuttingDown = true;

                var entries = new List<(string key, string type, string json)>();
                var now = DateTime.UtcNow;

                // 1. Partidas 1vs1 activas (humano vs humano y humano vs bot)
                List<GamePlayOneVsOne> active1v1;
                lock (games)
                {
                    active1v1 = games
                        .Where(g => g != null && g.IsActive && !g.IsFinished && !g.HasPaidOut && !g.IsSolitaire && g.Id > 0)
                        .ToList();
                }

                foreach (var g in active1v1)
                {
                    try
                    {
                        string json = JsonSerializer.Serialize(g, _snapshotJsonOptions);
                        entries.Add(($"1v1_{g.Id}", "1v1", json));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[MatchPersistence] Error serializando 1v1 #{g.Id}: {ex.Message}");
                    }
                }

                // 2. Salas privadas 1vs1 iniciadas
                List<KeyValuePair<string, Room1v1Session>> activeR1v1;
                lock (rooms1v1Lock)
                {
                    activeR1v1 = rooms1v1
                        .Where(kvp => kvp.Value != null && kvp.Value.GameStarted)
                        .ToList();
                }

                foreach (var kvp in activeR1v1)
                {
                    try
                    {
                        string json = JsonSerializer.Serialize(kvp.Value, _snapshotJsonOptions);
                        entries.Add(($"r1v1_{kvp.Key}", "r1v1", json));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[MatchPersistence] Error serializando sala 1v1 {kvp.Key}: {ex.Message}");
                    }
                }

                // 3. Salas 2vs2 activas (en curso)
                List<KeyValuePair<string, Room2v2Session>> activeR2v2;
                lock (rooms2v2Lock)
                {
                    activeR2v2 = rooms2v2
                        .Where(kvp => kvp.Value != null && kvp.Value.GameStarted && !kvp.Value.IsGameOver)
                        .ToList();
                }

                foreach (var kvp in activeR2v2)
                {
                    try
                    {
                        string json = JsonSerializer.Serialize(kvp.Value, _snapshotJsonOptions);
                        entries.Add(($"r2v2_{kvp.Key}", "r2v2", json));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[MatchPersistence] Error serializando sala 2v2 {kvp.Key}: {ex.Message}");
                    }
                }

                // 4. Sesiones solitario activas
                List<KeyValuePair<string, GamePlayOneVsOne>> activeSol;
                lock (solitaireLock)
                {
                    activeSol = solitaireSessions
                        .Where(kvp => kvp.Value != null && kvp.Value.IsActive && !kvp.Value.IsFinished)
                        .ToList();
                }

                foreach (var kvp in activeSol)
                {
                    try
                    {
                        string json = JsonSerializer.Serialize(kvp.Value, _snapshotJsonOptions);
                        entries.Add(($"sol_{kvp.Key}", "solitaire", json));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[MatchPersistence] Error serializando solitario {kvp.Key}: {ex.Message}");
                    }
                }

                using var scope = _staticScopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var existingSnapshots = await db.ActiveMatchSnapshots.ToListAsync();
                var activeKeys = new HashSet<string>(entries.Select(e => e.key), StringComparer.OrdinalIgnoreCase);

                // Eliminar partidas que ya finalizaron o ya no existen en RAM
                var stale = existingSnapshots.Where(s => !activeKeys.Contains(s.MatchKey)).ToList();
                if (stale.Count > 0)
                {
                    db.ActiveMatchSnapshots.RemoveRange(stale);
                }

                var existingByKey = existingSnapshots.ToDictionary(s => s.MatchKey, StringComparer.OrdinalIgnoreCase);

                foreach (var entry in entries)
                {
                    if (existingByKey.TryGetValue(entry.key, out var row))
                    {
                        row.MatchType = entry.type;
                        row.PayloadJson = entry.json;
                        row.UpdatedAt = now;
                    }
                    else
                    {
                        db.ActiveMatchSnapshots.Add(new ActiveMatchSnapshot
                        {
                            MatchKey = entry.key,
                            MatchType = entry.type,
                            PayloadJson = entry.json,
                            UpdatedAt = now
                        });
                    }
                }

                if (stale.Count > 0 || entries.Count > 0)
                {
                    await db.SaveChangesAsync();
                }

                if (isShutdown)
                {
                    Console.WriteLine($"[MatchPersistence] Apagado seguro: {entries.Count} partida(s) activa(s) guardada(s) en PostgreSQL.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MatchPersistence Save Error] {ex.Message}");
            }
            finally
            {
                _snapshotLock.Release();
            }
        }

        public static async Task RestoreActiveMatchesFromDbAsync()
        {
            if (_staticScopeFactory == null) return;

            try
            {
                using var scope = _staticScopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var cutoff = DateTime.UtcNow.AddMinutes(-30);
                var allSnapshots = await db.ActiveMatchSnapshots.ToListAsync();

                // Purgar snapshots vencidos (>30 min)
                var expired = allSnapshots.Where(s => s.UpdatedAt < cutoff).ToList();
                if (expired.Count > 0)
                {
                    db.ActiveMatchSnapshots.RemoveRange(expired);
                    await db.SaveChangesAsync();
                }

                var valid = allSnapshots.Where(s => s.UpdatedAt >= cutoff).ToList();
                if (valid.Count == 0)
                {
                    Console.WriteLine("[MatchPersistence] No hay partidas activas previas por restaurar.");
                    return;
                }

                var now = DateTime.UtcNow;
                int restored1v1 = 0, restoredR1v1 = 0, restoredR2v2 = 0, restoredSol = 0;

                foreach (var snap in valid)
                {
                    try
                    {
                        switch (snap.MatchType)
                        {
                            case "1v1":
                                {
                                    var g = JsonSerializer.Deserialize<GamePlayOneVsOne>(snap.PayloadJson, _snapshotJsonOptions);
                                    if (g != null && g.IsActive && !g.IsFinished && !g.HasPaidOut && g.Id > 0)
                                    {
                                        // Limpiar IDs efímeros previos y otorgar ventana fresca de reconexión
                                        g.IdPOne = $"restored_p1_{g.Id}";
                                        g.IdPTwo = g.IsBotMatch ? g.IdPTwo : $"restored_p2_{g.Id}";
                                        g.P1DisconnectedAt = now;
                                        g.P2DisconnectedAt = g.IsBotMatch ? null : now;
                                        g.LastTurnActionAt = now;
                                        g.IsHandTransitioning = false;

                                        lock (games)
                                        {
                                            if (!games.Any(existing => existing.Id == g.Id))
                                            {
                                                games.Add(g);
                                                restored1v1++;
                                            }
                                        }
                                    }
                                    break;
                                }
                            case "r1v1":
                                {
                                    string roomKey = snap.MatchKey.StartsWith("r1v1_") ? snap.MatchKey.Substring(5) : snap.MatchKey;
                                    var r = JsonSerializer.Deserialize<Room1v1Session>(snap.PayloadJson, _snapshotJsonOptions);
                                    if (r != null && r.GameStarted)
                                    {
                                        foreach (var seat in r.Seats)
                                        {
                                            seat.ConnectionId = $"restored_r1v1_{seat.SeatIndex}";
                                            seat.IsConnected = false;
                                            seat.DisconnectedAt = now;
                                        }
                                        lock (rooms1v1Lock)
                                        {
                                            if (!rooms1v1.ContainsKey(roomKey))
                                            {
                                                rooms1v1[roomKey] = r;
                                                restoredR1v1++;
                                            }
                                        }
                                    }
                                    break;
                                }
                            case "r2v2":
                                {
                                    string roomKey = snap.MatchKey.StartsWith("r2v2_") ? snap.MatchKey.Substring(5) : snap.MatchKey;
                                    var r = JsonSerializer.Deserialize<Room2v2Session>(snap.PayloadJson, _snapshotJsonOptions);
                                    if (r != null && r.GameStarted && !r.IsGameOver)
                                    {
                                        r.LastTurnStartedAt = now;
                                        r.IsHandResolving = false;
                                        foreach (var seat in r.Seats)
                                        {
                                            seat.ConnectionId = $"restored_r2v2_{seat.SeatIndex}";
                                            seat.IsConnected = false;
                                            seat.DisconnectedAt = now;
                                        }
                                        lock (rooms2v2Lock)
                                        {
                                            if (!rooms2v2.ContainsKey(roomKey))
                                            {
                                                rooms2v2[roomKey] = r;
                                                restoredR2v2++;
                                            }
                                        }
                                    }
                                    break;
                                }
                            case "solitaire":
                                {
                                    string solKey = snap.MatchKey.StartsWith("sol_") ? snap.MatchKey.Substring(4) : snap.MatchKey;
                                    var s = JsonSerializer.Deserialize<GamePlayOneVsOne>(snap.PayloadJson, _snapshotJsonOptions);
                                    if (s != null && s.IsActive && !s.IsFinished)
                                    {
                                        s.LastTurnActionAt = now;
                                        lock (solitaireLock)
                                        {
                                            if (!solitaireSessions.ContainsKey(solKey))
                                            {
                                                solitaireSessions[solKey] = s;
                                                restoredSol++;
                                            }
                                        }
                                    }
                                    break;
                                }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[MatchPersistence] Error restaurando snapshot {snap.MatchKey}: {ex.Message}");
                    }
                }

                _lastSnapshotRestoreUtc = DateTime.UtcNow;
                Console.WriteLine($"[MatchPersistence] Restauración completada: {restored1v1} 1v1, {restoredR1v1} salas 1v1, {restoredR2v2} salas 2v2, {restoredSol} solitarios.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MatchPersistence Restore Error] {ex.Message}");
            }
        }

        public static async Task BroadcastServerRestartingAsync()
        {
            if (_staticHubContext == null) return;
            try
            {
                await _staticHubContext.Clients.All.SendAsync("ServerRestarting", new
                {
                    message = "Actualizando el servidor... tu partida y monedas están a salvo. Reconectando automáticamente.",
                    timestamp = DateTime.UtcNow
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[MatchPersistence Broadcast Error] {ex.Message}");
            }
        }

        public static object? GetActiveMatchForUser(string? userId, string? username)
        {
            string cleanUid = (userId ?? "").Trim();
            string cleanName = (username ?? "").Trim();
            if (string.IsNullOrEmpty(cleanUid) && string.IsNullOrEmpty(cleanName)) return null;

            lock (games)
            {
                var now = DateTime.UtcNow;
                var match = games.FirstOrDefault(g =>
                {
                    if (g == null || !g.IsActive || g.IsFinished || g.HasPaidOut || g.IsSolitaire) return false;
                    bool isP1 = (!string.IsNullOrEmpty(cleanUid) && string.Equals(g.UserIdPOne, cleanUid, StringComparison.OrdinalIgnoreCase)) ||
                                (!string.IsNullOrEmpty(cleanName) && string.Equals(g.NamePOne?.Trim(), cleanName, StringComparison.OrdinalIgnoreCase));
                    bool isP2 = !g.IsBotMatch && (
                                (!string.IsNullOrEmpty(cleanUid) && string.Equals(g.UserIdPTwo, cleanUid, StringComparison.OrdinalIgnoreCase)) ||
                                (!string.IsNullOrEmpty(cleanName) && string.Equals(g.NamePTwo?.Trim(), cleanName, StringComparison.OrdinalIgnoreCase)));
                    return isP1 || isP2;
                });

                if (match == null) return null;

                bool isPlayerOne = (!string.IsNullOrEmpty(cleanUid) && string.Equals(match.UserIdPOne, cleanUid, StringComparison.OrdinalIgnoreCase)) ||
                                   (!string.IsNullOrEmpty(cleanName) && string.Equals(match.NamePOne?.Trim(), cleanName, StringComparison.OrdinalIgnoreCase));

                const int maxGrace = 60;
                DateTime? discAt = isPlayerOne ? match.P1DisconnectedAt : match.P2DisconnectedAt;
                DateTime refTime = discAt ?? match.LastTurnActionAt;
                int elapsed = refTime != default ? (int)Math.Max(0, (now - refTime).TotalSeconds) : 0;
                int remaining = Math.Max(0, maxGrace - elapsed);
                if (remaining <= 0) return null;

                string roomName = !string.IsNullOrWhiteSpace(match.RoomName) ? match.RoomName : $"sala-reconectar-{match.Id}";

                return new
                {
                    hasActiveMatch = true,
                    gameId = match.Id,
                    roomName = roomName,
                    isBotMatch = match.IsBotMatch,
                    isPlayerOne = isPlayerOne,
                    opponentName = isPlayerOne ? (match.NamePTwo ?? "Rival") : (match.NamePOne ?? "Rival"),
                    bet = match.Coins,
                    pointsOwn = isPlayerOne ? match.PointsOne : match.PointsTwo,
                    pointsOpp = isPlayerOne ? match.PointsTwo : match.PointsOne,
                    roundOwn = isPlayerOne ? match.RoundOne : match.RoundTwo,
                    roundOpp = isPlayerOne ? match.RoundTwo : match.RoundOne,
                    isInTumba = (isPlayerOne ? match.IsTumbaOne : match.IsTumbaTwo) || match.PointsOne >= 9 || match.PointsTwo >= 9,
                    maxGraceSeconds = maxGrace,
                    graceRemainingSeconds = remaining
                };
            }
        }

        public static bool HasActiveTournamentGame(string roomKey)
        {
            if (string.IsNullOrWhiteSpace(roomKey)) return false;
            lock (games)
            {
                return games.Any(g => g != null && g.IsActive && !g.IsFinished && !g.HasPaidOut &&
                    string.Equals(g.RoomName, roomKey, StringComparison.OrdinalIgnoreCase));
            }
        }

        public static HashSet<string> GetSeatedIdentifiersInRoom1v1(string roomKey)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(roomKey)) return result;
            lock (rooms1v1Lock)
            {
                if (rooms1v1.TryGetValue(roomKey.Trim().ToLowerInvariant(), out var session) && session != null)
                {
                    foreach (var seat in session.Seats.Where(s => s.IsConnected))
                    {
                        if (!string.IsNullOrWhiteSpace(seat.UserId)) result.Add(seat.UserId.Trim());
                        if (!string.IsNullOrWhiteSpace(seat.Name)) result.Add(seat.Name.Trim());
                    }
                }
            }
            return result;
        }
    }
}
