using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PericonAPI.Data;
using PericonAPI.Hubs;
using PericonAPI.Models;

namespace PericonAPI.Classes
{
    public class TournamentScheduler : BackgroundService
    {
        public const int ScheduledHourVet = 20; // 8:00 PM Hora Venezuela
        public const int GraceMinutes = 3;      // 3 minutos de gracia para entrar/reconectar
        public const int ReminderMinutesBefore = 15; // Aviso a las 7:45 PM VET
        private static readonly SemaphoreSlim _startLock = new(1, 1);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IFcmPushService _fcmPush;
        private readonly IHubContext<MessagingHub> _hubContext;

        public TournamentScheduler(
            IServiceScopeFactory scopeFactory,
            IFcmPushService fcmPush,
            IHubContext<MessagingHub> hubContext)
        {
            _scopeFactory = scopeFactory;
            _fcmPush = fcmPush;
            _hubContext = hubContext;
        }

        public static DateTime GetNext8PmVzlaUtc(DateTime? referenceUtc = null)
        {
            var refUtc = referenceUtc ?? DateTime.UtcNow;
            var vetNow = refUtc.Add(VenezuelaTime.UtcOffset);
            var targetVet = vetNow.Date.AddHours(ScheduledHourVet);
            if (vetNow >= targetVet)
            {
                targetVet = targetVet.AddDays(1);
            }
            // Convertir de VET (UTC-4) a UTC
            return DateTime.SpecifyKind(targetVet.Subtract(VenezuelaTime.UtcOffset), DateTimeKind.Utc);
        }

        public static string FormatScheduledVzla(DateTime? utc)
        {
            if (!utc.HasValue) return "8:00 PM VET";
            var vetNow = VenezuelaTime.Now;
            var targetVet = utc.Value.Add(VenezuelaTime.UtcOffset);
            string dayLabel = targetVet.Date == vetNow.Date
                ? "Hoy"
                : (targetVet.Date == vetNow.Date.AddDays(1) ? "Mañana" : targetVet.ToString("dd/MM"));
            return $"{dayLabel} {targetVet:hh:mm tt} VET";
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            Console.WriteLine("[TournamentScheduler] Iniciado: horario fijo 8:00 PM VET, aviso 15m antes, gracia 3m.");
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await TickAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[TournamentScheduler Error] {ex.Message}");
                }

                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }

        private async Task TickAsync(CancellationToken ct)
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;

            // 1. Revisar torneos en fase Inscripciones
            var openTournaments = await db.Tournaments
                .Where(t => t.Status == "Inscripciones")
                .ToListAsync(ct);

            foreach (var t in openTournaments)
            {
                try
                {
                    if (!t.ScheduledStartAtUtc.HasValue)
                    {
                        t.ScheduledStartAtUtc = GetNext8PmVzlaUtc(now);
                        t.ReminderSent = false;
                        await db.SaveChangesAsync(ct);
                    }

                    var startUtc = t.ScheduledStartAtUtc.Value;

                    // Aviso 15 minutos antes (7:45 PM VET)
                    if (!t.ReminderSent && now >= startUtc.AddMinutes(-ReminderMinutesBefore) && now < startUtc)
                    {
                        t.ReminderSent = true;
                        await db.SaveChangesAsync(ct);

                        var participants = await db.TournamentParticipants
                            .Where(p => p.TournamentId == t.Id)
                            .ToListAsync(ct);

                        foreach (var p in participants)
                        {
                            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == p.UserId, ct);
                            if (user != null && !user.IsVirtualBot)
                            {
                                _ = _fcmPush.SendToUserAsync(
                                    p.UserId,
                                    "⏰ Torneo El Pericón en 15 minutos",
                                    $"Tu torneo arranca a las 8:00 PM VET ({participants.Count}/{t.MaxParticipants} inscritos). ¡Entra ya para asegurar tu mesa!",
                                    "TOURNAMENT_REMINDER",
                                    "/desk",
                                    t.Id
                                );
                            }
                        }

                        await _hubContext.Clients.All.SendAsync("TournamentUpdated", new
                        {
                            tournamentId = t.Id,
                            status = t.Status,
                            reminder = true,
                            message = "⏰ ¡El torneo de las 8:00 PM VET inicia en 15 minutos!"
                        }, ct);

                        Console.WriteLine($"[TournamentScheduler] Aviso 15m enviado para Torneo #{t.Id} ({participants.Count} inscritos).");
                    }

                    // Arranque automático exacto a las 8:00 PM VET
                    if (now >= startUtc)
                    {
                        await LaunchTournamentAtScheduleAsync(db, t, now, ct);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[TournamentScheduler Error Torneo #{t.Id}] {ex.Message}\n{ex.StackTrace}");
                }
            }

            // 2. Revisar ventana de gracia de 3 minutos (W.O.) en partidas "EnJuego"
            await EnforceGraceWindowAsync(db, now, ct);
        }

        public static async Task<(bool success, string message, string status)> StartWithExactRulesAsync(
            AppDbContext db,
            Tournament tournament,
            IFcmPushService? fcmPush,
            IHubContext<MessagingHub>? hubContext,
            bool createNextDayOnCancel,
            DateTime now,
            CancellationToken ct = default)
        {
            await _startLock.WaitAsync(ct);
            try
            {
            // Re-verificar estado fresco en BD para impedir doble arranque o doble reembolso entre Scheduler y Admin
            var freshStatus = await db.Tournaments
                .AsNoTracking()
                .Where(x => x.Id == tournament.Id)
                .Select(x => x.Status)
                .FirstOrDefaultAsync(ct);
            if (freshStatus == null || freshStatus != "Inscripciones")
            {
                return (true, $"El torneo #{tournament.Id} ya fue procesado (Estado: {freshStatus ?? "NoEncontrado"}).", freshStatus ?? tournament.Status);
            }

            var participants = await db.TournamentParticipants
                .Where(p => p.TournamentId == tournament.Id)
                .OrderBy(p => p.SlotIndex)
                .ToListAsync(ct);

            var botIds = (await db.Users.Where(u => u.IsVirtualBot).Select(u => u.Id).ToListAsync(ct)).ToHashSet();
            var humanParticipants = participants.Where(p => !botIds.Contains(p.UserId)).ToList();

            // 0 inscritos: reprogramar para mañana 8:00 PM VET
            if (participants.Count == 0)
            {
                tournament.ScheduledStartAtUtc = GetNext8PmVzlaUtc(now.AddMinutes(1));
                tournament.ReminderSent = false;
                await db.SaveChangesAsync(ct);
                return (true, "Sin inscritos. Reprogramado para mañana a las 8:00 PM VET.", tournament.Status);
            }

            // 1 solo jugador real (sin bots de prueba manuales): CANCELAR y REEMBOLSAR monedas
            if (participants.Count == 1 || (humanParticipants.Count == 1 && participants.Count < 3))
            {
                foreach (var hp in humanParticipants)
                {
                    var dbUser = await db.Users.FindAsync(new object[] { hp.UserId }, ct);
                    if (dbUser != null && tournament.BuyInCoins > 0)
                    {
                        dbUser.Coins += tournament.BuyInCoins;
                    }
                    if (fcmPush != null)
                    {
                        _ = fcmPush.SendToUserAsync(
                            hp.UserId,
                            "Torneo cancelado — Reembolso aplicado",
                            $"Solo hubo 1 jugador inscrito. Tus {tournament.BuyInCoins} monedas fueron reembolsadas.",
                            "TOURNAMENT_CANCELLED",
                            "/desk",
                            tournament.Id
                        );
                    }
                }

                tournament.Status = "Cancelado";
                tournament.FinishedAt = now;
                await db.SaveChangesAsync(ct);

                if (createNextDayOnCancel)
                {
                    db.Tournaments.Add(new Tournament
                    {
                        Name = "Torneo Diario El Pericón (8:00 PM)",
                        IsPrivate = false,
                        Password = "",
                        BuyInCoins = tournament.BuyInCoins >= 1000 ? tournament.BuyInCoins : 1000,
                        MaxParticipants = 4,
                        CurrentParticipants = 0,
                        Status = "Inscripciones",
                        TotalPot = 4 * (tournament.BuyInCoins >= 1000 ? tournament.BuyInCoins : 1000),
                        HouseCommission = (int)Math.Round(4 * (tournament.BuyInCoins >= 1000 ? tournament.BuyInCoins : 1000) * 0.10),
                        ScheduledStartAtUtc = GetNext8PmVzlaUtc(now.AddMinutes(1)),
                        ReminderSent = false,
                        CreatedAt = now
                    });
                    await db.SaveChangesAsync(ct);
                }

                if (hubContext != null)
                {
                    await hubContext.Clients.All.SendAsync("TournamentUpdated", new
                    {
                        tournamentId = tournament.Id,
                        status = "Cancelado",
                        message = "Torneo cancelado por falta de participantes (1/4). Entrada reembolsada."
                    }, ct);
                }

                return (true, "Solo 1 jugador inscrito. Torneo cancelado y monedas reembolsadas.", "Cancelado");
            }

            // Limpiar cruces previos si existían
            var oldMatches = await db.TournamentMatches.Where(m => m.TournamentId == tournament.Id).ToListAsync(ct);
            if (oldMatches.Count > 0) db.TournamentMatches.RemoveRange(oldMatches);

            tournament.StartedAt = now;

            // EXACTAMENTE 2 inscritos: Gran Final directa por el pozo apostado de los 2 (sin bots)
            if (participants.Count == 2)
            {
                tournament.Status = "Final";
                tournament.MaxParticipants = 2;
                tournament.CurrentParticipants = 2;
                tournament.TotalPot = 2 * tournament.BuyInCoins;
                tournament.HouseCommission = (int)Math.Round(tournament.TotalPot * 0.10);

                db.TournamentMatches.Add(new TournamentMatch
                {
                    TournamentId = tournament.Id,
                    Round = "Final",
                    MatchIndex = 0,
                    PlayerOneId = participants[0].UserId,
                    PlayerOneUsername = participants[0].Username,
                    PlayerTwoId = participants[1].UserId,
                    PlayerTwoUsername = participants[1].Username,
                    Status = "EnJuego",
                    MatchOpenedAtUtc = now,
                    UpdatedAt = now
                });

                await db.SaveChangesAsync(ct);
                await NotifyMatchStartAsync(participants, botIds, tournament, "🔥 ¡Arrancó tu Gran Final! Entra ya (tienes 3 min de gracia).", fcmPush, hubContext, ct);
                return (true, "¡Torneo iniciado con 2 jugadores! Gran Final directa por su pozo apostado.", "Final");
            }

            // EXACTAMENTE 3 inscritos: agregar 1 bot virtual 50/50 discreto para completar los 4 (NUNCA bye)
            if (participants.Count == 3)
            {
                var usedIds = participants.Select(p => p.UserId).ToHashSet();
                var bot = await db.Users
                    .Where(u => u.IsVirtualBot && u.IsActive && !usedIds.Contains(u.Id))
                    .OrderBy(u => u.Id)
                    .FirstOrDefaultAsync(ct);

                if (bot == null)
                {
                    return (false, "Falta 1 jugador y no hay bot virtual disponible en la base de datos.", tournament.Status);
                }

                var botPart = new TournamentParticipant
                {
                    TournamentId = tournament.Id,
                    UserId = bot.Id,
                    Username = bot.Username,
                    AvatarUrl = bot.AvatarUrl ?? "/avatar.png",
                    SlotIndex = 3,
                    JoinedAt = now
                };
                db.TournamentParticipants.Add(botPart);
                participants.Add(botPart);
                botIds.Add(bot.Id);
            }

            // 4 jugadores (reales o 3 reales + 1 bot, o prueba manual con bots): 2 Semifinales + Gran Final
            tournament.Status = "Semifinal";
            tournament.MaxParticipants = 4;
            tournament.CurrentParticipants = 4;
            tournament.TotalPot = 4 * tournament.BuyInCoins;
            tournament.HouseCommission = (int)Math.Round(tournament.TotalPot * 0.10);

            for (int i = 0; i < 2; i++)
            {
                var p1 = participants[i * 2];
                var p2 = participants[i * 2 + 1];
                db.TournamentMatches.Add(new TournamentMatch
                {
                    TournamentId = tournament.Id,
                    Round = "Semifinal",
                    MatchIndex = i,
                    PlayerOneId = p1.UserId,
                    PlayerOneUsername = p1.Username,
                    PlayerTwoId = p2.UserId,
                    PlayerTwoUsername = p2.Username,
                    Status = "EnJuego",
                    MatchOpenedAtUtc = now,
                    UpdatedAt = now
                });
            }

            db.TournamentMatches.Add(new TournamentMatch
            {
                TournamentId = tournament.Id,
                Round = "Final",
                MatchIndex = 0,
                Status = "Pendiente",
                UpdatedAt = now
            });

            await db.SaveChangesAsync(ct);
            await ResolveBotVsBotMatchesAsync(db, tournament.Id, botIds, now, ct);
            await NotifyMatchStartAsync(participants, botIds, tournament, "🔥 ¡Arrancó tu Torneo de las 8:00 PM! Tu mesa ya está abierta (3 min de gracia).", fcmPush, hubContext, ct);

            return (true, "¡Torneo iniciado con 4 jugadores! Semifinales en curso.", "Semifinal");
            }
            finally
            {
                _startLock.Release();
            }
        }

        private async Task LaunchTournamentAtScheduleAsync(AppDbContext db, Tournament t, DateTime now, CancellationToken ct)
        {
            var result = await StartWithExactRulesAsync(db, t, _fcmPush, _hubContext, createNextDayOnCancel: true, now, ct);
            Console.WriteLine($"[TournamentScheduler] Arranque 8:00 PM Torneo #{t.Id}: {result.message}");
        }

        private static async Task NotifyMatchStartAsync(
            List<TournamentParticipant> participants,
            HashSet<int> botIds,
            Tournament tournament,
            string body,
            IFcmPushService? fcmPush,
            IHubContext<MessagingHub>? hubContext,
            CancellationToken ct)
        {
            if (fcmPush != null)
            {
                foreach (var p in participants)
                {
                    if (!botIds.Contains(p.UserId))
                    {
                        _ = fcmPush.SendToUserAsync(p.UserId, "🏆 ¡Arrancó el Torneo El Pericón!", body, "TOURNAMENT_STARTED", "/desk", tournament.Id);
                    }
                }
            }

            if (hubContext != null)
            {
                await hubContext.Clients.All.SendAsync("TournamentUpdated", new
                {
                    tournamentId = tournament.Id,
                    status = tournament.Status,
                    started = true,
                    message = body
                }, ct);
            }
        }

        public static async Task ResolveBotVsBotMatchesAsync(AppDbContext db, int tournamentId, HashSet<int> botIds, DateTime now, CancellationToken ct = default)
        {
            var matches = await db.TournamentMatches
                .Where(m => m.TournamentId == tournamentId && m.Round == "Semifinal" && m.Status == "EnJuego")
                .ToListAsync(ct);

            var finalMatch = await db.TournamentMatches
                .FirstOrDefaultAsync(m => m.TournamentId == tournamentId && m.Round == "Final", ct);

            var tournament = await db.Tournaments.FindAsync(new object[] { tournamentId }, ct);
            bool changed = false;
            var rng = new Random();

            foreach (var m in matches)
            {
                if (m.PlayerOneId.HasValue && m.PlayerTwoId.HasValue &&
                    botIds.Contains(m.PlayerOneId.Value) && botIds.Contains(m.PlayerTwoId.Value))
                {
                    bool p1Wins = rng.Next(2) == 0;
                    int winId = p1Wins ? m.PlayerOneId.Value : m.PlayerTwoId.Value;
                    string winName = p1Wins ? (m.PlayerOneUsername ?? "Jugador") : (m.PlayerTwoUsername ?? "Jugador");
                    int loseId = p1Wins ? m.PlayerTwoId.Value : m.PlayerOneId.Value;

                    await AdvanceMatchWinnerAsync(db, tournament, m, finalMatch, winId, winName, loseId, now, ct);
                    changed = true;
                }
            }

            if (changed) await db.SaveChangesAsync(ct);
        }

        private async Task EnforceGraceWindowAsync(AppDbContext db, DateTime now, CancellationToken ct)
        {
            var cutoff = now.AddMinutes(-GraceMinutes);
            var staleMatches = await db.TournamentMatches
                .Where(m => m.Status == "EnJuego" && m.MatchOpenedAtUtc.HasValue && m.MatchOpenedAtUtc.Value <= cutoff)
                .ToListAsync(ct);

            if (staleMatches.Count == 0) return;

            var botIds = (await db.Users.Where(u => u.IsVirtualBot).Select(u => u.Id).ToListAsync(ct)).ToHashSet();

            foreach (var m in staleMatches)
            {
                string roomKey = m.Round == "Final"
                    ? $"sala-torneo-{m.TournamentId}-final"
                    : $"sala-torneo-{m.TournamentId}-m{m.MatchIndex}";

                // Si ya están jugando la partida en vivo, jamás descalificar
                if (MessagingHub.HasActiveTournamentGame(roomKey)) continue;

                var seated = MessagingHub.GetSeatedIdentifiersInRoom1v1(roomKey);

                bool p1IsBot = m.PlayerOneId.HasValue && botIds.Contains(m.PlayerOneId.Value);
                bool p2IsBot = m.PlayerTwoId.HasValue && botIds.Contains(m.PlayerTwoId.Value);

                bool p1Present = p1IsBot ||
                    (m.PlayerOneId.HasValue && seated.Contains(m.PlayerOneId.Value.ToString())) ||
                    (!string.IsNullOrWhiteSpace(m.PlayerOneUsername) && seated.Contains(m.PlayerOneUsername.Trim()));

                bool p2Present = p2IsBot ||
                    (m.PlayerTwoId.HasValue && seated.Contains(m.PlayerTwoId.Value.ToString())) ||
                    (!string.IsNullOrWhiteSpace(m.PlayerTwoUsername) && seated.Contains(m.PlayerTwoUsername.Trim()));

                var tournament = await db.Tournaments.FindAsync(new object[] { m.TournamentId }, ct);
                if (tournament == null || tournament.Status == "Finalizado" || tournament.Status == "Cancelado") continue;

                var finalMatch = m.Round == "Semifinal"
                    ? await db.TournamentMatches.FirstOrDefaultAsync(fm => fm.TournamentId == m.TournamentId && fm.Round == "Final", ct)
                    : null;

                if (p1Present && !p2Present && m.PlayerOneId.HasValue)
                {
                    await AdvanceMatchWinnerAsync(db, tournament, m, finalMatch, m.PlayerOneId.Value, m.PlayerOneUsername ?? "Jugador", m.PlayerTwoId, now, ct);
                    Console.WriteLine($"[TournamentScheduler W.O.] Torneo #{m.TournamentId} {m.Round}: gana {m.PlayerOneUsername} por incomparecencia de {m.PlayerTwoUsername} (>3m).");
                }
                else if (p2Present && !p1Present && m.PlayerTwoId.HasValue)
                {
                    await AdvanceMatchWinnerAsync(db, tournament, m, finalMatch, m.PlayerTwoId.Value, m.PlayerTwoUsername ?? "Jugador", m.PlayerOneId, now, ct);
                    Console.WriteLine($"[TournamentScheduler W.O.] Torneo #{m.TournamentId} {m.Round}: gana {m.PlayerTwoUsername} por incomparecencia de {m.PlayerOneUsername} (>3m).");
                }
                else if (!p1Present && !p2Present)
                {
                    m.Status = "Finalizado";
                    m.UpdatedAt = now;
                    Console.WriteLine($"[TournamentScheduler W.O.] Torneo #{m.TournamentId} {m.Round}: ambos ausentes (>3m), mesa cerrada.");

                    // Evitar torneos zombis bloqueando /api/tournaments/active si ya no quedan cruces activos
                    await db.SaveChangesAsync(ct);
                    if (m.Round == "Final")
                    {
                        tournament.Status = "Cancelado";
                        tournament.FinishedAt = now;
                    }
                    else
                    {
                        var remainingActive = await db.TournamentMatches
                            .AnyAsync(x => x.TournamentId == tournament.Id && x.Id != m.Id && x.Round == "Semifinal" && x.Status == "EnJuego", ct);
                        var otherWinner = await db.TournamentMatches
                            .FirstOrDefaultAsync(x => x.TournamentId == tournament.Id && x.Id != m.Id && x.Round == "Semifinal" && x.Status == "Finalizado" && x.WinnerId.HasValue, ct);
                        if (!remainingActive && otherWinner == null)
                        {
                            tournament.Status = "Cancelado";
                            tournament.FinishedAt = now;
                        }
                        else if (!remainingActive && otherWinner != null && otherWinner.WinnerId.HasValue)
                        {
                            tournament.Status = "Finalizado";
                            tournament.WinnerUserId = otherWinner.WinnerId;
                            tournament.WinnerUsername = otherWinner.WinnerUsername;
                            tournament.FinishedAt = now;

                            int prize = tournament.TotalPot - tournament.HouseCommission;
                            if (prize <= 0) prize = (int)Math.Round(tournament.TotalPot * 0.90);
                            var dbWinner = await db.Users.FindAsync(new object[] { otherWinner.WinnerId.Value }, ct);
                            if (dbWinner != null && prize > 0)
                            {
                                dbWinner.Coins += prize;
                            }
                        }
                    }
                }

                await db.SaveChangesAsync(ct);

                await _hubContext.Clients.All.SendAsync("TournamentUpdated", new
                {
                    tournamentId = tournament.Id,
                    round = m.Round,
                    winner = m.WinnerUsername,
                    status = tournament.Status,
                    walkover = true
                }, ct);
            }
        }

        private static async Task AdvanceMatchWinnerAsync(
            AppDbContext db,
            Tournament? tournament,
            TournamentMatch match,
            TournamentMatch? finalMatch,
            int winId,
            string winName,
            int? loseId,
            DateTime now,
            CancellationToken ct)
        {
            match.WinnerId = winId;
            match.WinnerUsername = winName;
            match.Status = "Finalizado";
            match.UpdatedAt = now;

            if (loseId.HasValue)
            {
                var loserPart = await db.TournamentParticipants
                    .FirstOrDefaultAsync(p => p.TournamentId == match.TournamentId && p.UserId == loseId.Value, ct);
                if (loserPart != null)
                {
                    loserPart.IsEliminated = true;
                    loserPart.EliminatedInRound = match.Round;
                }
            }

            if (match.Round == "Semifinal" && finalMatch != null)
            {
                if (match.MatchIndex == 0)
                {
                    finalMatch.PlayerOneId = winId;
                    finalMatch.PlayerOneUsername = winName;
                }
                else
                {
                    finalMatch.PlayerTwoId = winId;
                    finalMatch.PlayerTwoUsername = winName;
                }

                if (finalMatch.PlayerOneId.HasValue && finalMatch.PlayerTwoId.HasValue && tournament != null)
                {
                    finalMatch.Status = "EnJuego";
                    finalMatch.MatchOpenedAtUtc = now;
                    finalMatch.UpdatedAt = now;
                    tournament.Status = "Final";
                }
            }
            else if (match.Round == "Final" && tournament != null)
            {
                tournament.Status = "Finalizado";
                tournament.WinnerUserId = winId;
                tournament.WinnerUsername = winName;
                tournament.RunnerUpUserId = loseId;
                tournament.FinishedAt = now;

                int prize = tournament.TotalPot - tournament.HouseCommission;
                if (prize <= 0) prize = (int)Math.Round(tournament.TotalPot * 0.90);

                var dbWinner = await db.Users.FindAsync(new object[] { winId }, ct);
                if (dbWinner != null && prize > 0)
                {
                    dbWinner.Coins += prize;
                }
            }
        }
    }
}
