using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PericonAPI.Classes;
using PericonAPI.Data;
using PericonAPI.Hubs;
using PericonAPI.Models;

namespace PericonAPI.Controllers
{
    [ApiController]
    [Route("api/tournaments")]
    public class TournamentController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IFcmPushService _fcmPush;
        private readonly IHubContext<MessagingHub> _hubContext;

        public TournamentController(
            AppDbContext context,
            IFcmPushService fcmPush,
            IHubContext<MessagingHub> hubContext)
        {
            _context = context;
            _fcmPush = fcmPush;
            _hubContext = hubContext;
        }

        public class JoinTournamentDto
        {
            public int TournamentId { get; set; }
            public int UserId { get; set; }
            public string? Password { get; set; }
            public bool UseTicket { get; set; } = false;
        }

        public class CreateTournamentDto
        {
            public string Name { get; set; } = "Torneo Diario El Pericón (8:00 PM)";
            public bool IsPrivate { get; set; } = false;
            public string Password { get; set; } = "";
            public int BuyInCoins { get; set; } = 1000;
            public int MaxParticipants { get; set; } = 4;
        }

        private async Task<Tournament> EnsureOpenTournamentRoomAsync(Tournament? template = null)
        {
            var openRoom = await _context.Tournaments
                .Where(t => t.Status == "Inscripciones" && t.CurrentParticipants < t.MaxParticipants)
                .OrderByDescending(t => t.Id)
                .FirstOrDefaultAsync();

            if (openRoom != null) return openRoom;

            int todayRoomsCount = await _context.Tournaments
                .CountAsync(t => t.Status != "Cancelado");
            int nextNumber = todayRoomsCount + 1;

            int buyIn = (template?.BuyInCoins ?? 0) >= 1000 ? template!.BuyInCoins : 1000;
            var newRoom = new Tournament
            {
                Name = $"Torneo Diario #{nextNumber} (8:00 PM)",
                IsPrivate = false,
                Password = "",
                BuyInCoins = buyIn,
                MaxParticipants = 4,
                CurrentParticipants = 0,
                Status = "Inscripciones",
                TotalPot = 4 * buyIn,
                HouseCommission = (int)Math.Round(4 * buyIn * 0.10),
                ScheduledStartAtUtc = template?.ScheduledStartAtUtc ?? TournamentScheduler.GetNext8PmVzlaUtc(),
                ReminderSent = false,
                CreatedAt = DateTime.UtcNow
            };
            _context.Tournaments.Add(newRoom);
            await _context.SaveChangesAsync();
            return newRoom;
        }

        public class RespondInviteDto
        {
            public int InviteId { get; set; }
            public int UserId { get; set; }
            public bool Accept { get; set; }
        }

        [HttpGet("my-pending-invite")]
        public async Task<IActionResult> GetMyPendingInvite([FromQuery] int userId)
        {
            if (userId <= 0) return Ok(new { hasInvite = false });

            var nowUtc = DateTime.UtcNow;
            var invite = await _context.TournamentTicketInvites
                .Where(i => i.UserId == userId && i.Status == "Pendiente")
                .OrderByDescending(i => i.Id)
                .FirstOrDefaultAsync();

            if (invite == null) return Ok(new { hasInvite = false });

            if (nowUtc >= invite.ExpiresAtUtc)
            {
                invite.Status = "Vencido";
                invite.RespondedAtUtc = nowUtc;
                await _context.SaveChangesAsync();
                return Ok(new { hasInvite = false, expired = true });
            }

            return Ok(new
            {
                hasInvite = true,
                invite = new
                {
                    id = invite.Id,
                    tournamentId = invite.TournamentId,
                    tournamentName = invite.TournamentName,
                    reason = invite.Reason,
                    expiresAtUtc = invite.ExpiresAtUtc,
                    expiresAtVzla = TournamentScheduler.FormatScheduledVzla(invite.ExpiresAtUtc)
                }
            });
        }

        [HttpPost("respond-invite")]
        public async Task<IActionResult> RespondInvite([FromBody] RespondInviteDto dto)
        {
            if (dto == null || dto.InviteId <= 0 || dto.UserId <= 0)
            {
                return BadRequest(new { message = "Datos de invitación inválidos." });
            }

            var invite = await _context.TournamentTicketInvites.FindAsync(dto.InviteId);
            if (invite == null || invite.UserId != dto.UserId)
            {
                return NotFound(new { message = "Invitación no encontrada." });
            }

            if (invite.Status != "Pendiente")
            {
                return BadRequest(new { message = $"Esta invitación ya fue procesada ({invite.Status})." });
            }

            var nowUtc = DateTime.UtcNow;
            if (nowUtc >= invite.ExpiresAtUtc)
            {
                invite.Status = "Vencido";
                invite.RespondedAtUtc = nowUtc;
                await _context.SaveChangesAsync();
                return BadRequest(new { message = "Esta invitación ya venció (era válida solo para el torneo de hoy)." });
            }

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            if (!dto.Accept)
            {
                invite.Status = "Rechazado";
                invite.RespondedAtUtc = nowUtc;
                await _context.SaveChangesAsync();

                _ = _fcmPush.SendToAdminsAsync(
                    $"❌ Invitación rechazada ({user.Username})",
                    $"{user.Username} rechazó la entrada gratis para {invite.TournamentName}.",
                    "tournament_invite_rejected",
                    "/admin",
                    invite.Id
                );

                return Ok(new
                {
                    accepted = false,
                    message = "Has rechazado la invitación al torneo de hoy."
                });
            }

            // Aceptada: inscribir inmediatamente en una sala abierta de HOY sin cobrar monedas
            var tournament = await EnsureOpenTournamentRoomAsync();
            var alreadyIn = await _context.TournamentParticipants
                .AnyAsync(p => p.TournamentId == tournament.Id && p.UserId == user.Id);
            if (alreadyIn)
            {
                invite.Status = "Aceptado";
                invite.RespondedAtUtc = nowUtc;
                await _context.SaveChangesAsync();
                return Ok(new
                {
                    accepted = true,
                    tournamentId = tournament.Id,
                    message = "Ya estás inscrito en el torneo de hoy."
                });
            }

            var currentCount = await _context.TournamentParticipants
                .CountAsync(p => p.TournamentId == tournament.Id);

            if (currentCount >= tournament.MaxParticipants)
            {
                tournament = await EnsureOpenTournamentRoomAsync(tournament);
                currentCount = 0;
            }

            var participant = new TournamentParticipant
            {
                TournamentId = tournament.Id,
                UserId = user.Id,
                Username = user.Username,
                AvatarUrl = user.AvatarUrl ?? "/avatar.png",
                SlotIndex = currentCount,
                JoinedAt = nowUtc
            };

            _context.TournamentParticipants.Add(participant);
            tournament.CurrentParticipants = currentCount + 1;
            tournament.TotalPot = tournament.CurrentParticipants * tournament.BuyInCoins;
            tournament.HouseCommission = (int)Math.Round(tournament.TotalPot * 0.10);
            if (!tournament.ScheduledStartAtUtc.HasValue)
            {
                tournament.ScheduledStartAtUtc = TournamentScheduler.GetNext8PmVzlaUtc();
            }

            invite.Status = "Aceptado";
            invite.TournamentId = tournament.Id;
            invite.RespondedAtUtc = nowUtc;
            await _context.SaveChangesAsync();

            if (tournament.CurrentParticipants >= tournament.MaxParticipants)
            {
                await EnsureOpenTournamentRoomAsync(tournament);
            }

            _ = _fcmPush.SendToAdminsAsync(
                $"✅ Invitación ACEPTADA ({tournament.CurrentParticipants}/{tournament.MaxParticipants})",
                $"{user.Username} aceptó su entrada gratis y ya quedó inscrito en {tournament.Name}.",
                "tournament_join",
                "/desk",
                tournament.Id
            );

            string schedLabel = TournamentScheduler.FormatScheduledVzla(tournament.ScheduledStartAtUtc);
            return Ok(new
            {
                accepted = true,
                tournamentId = tournament.Id,
                message = $"¡Listo! Aceptaste tu entrada gratis y ya estás inscrito en {tournament.Name} ({schedLabel})."
            });
        }

        [HttpGet("active")]
        public async Task<IActionResult> GetActiveTournament([FromQuery] int? tournamentId = null)
        {
            var existingTournaments = await _context.Tournaments
                .Where(t => t.Status != "Cancelado")
                .OrderBy(t => t.Id)
                .ToListAsync();

            // Garantizar que siempre haya una sala abierta con cupos disponibles para las 8:00 PM VET
            var openRoom = existingTournaments
                .LastOrDefault(t => t.Status == "Inscripciones" && t.CurrentParticipants < t.MaxParticipants);

            if (openRoom == null)
            {
                var template = existingTournaments.LastOrDefault();
                openRoom = await EnsureOpenTournamentRoomAsync(template);
                existingTournaments.Add(openRoom);
            }

            foreach (var tr in existingTournaments.Where(x => x.Status == "Inscripciones" && !x.ScheduledStartAtUtc.HasValue))
            {
                tr.ScheduledStartAtUtc = TournamentScheduler.GetNext8PmVzlaUtc();
                await _context.SaveChangesAsync();
            }

            Tournament? tournament = null;
            if (tournamentId.HasValue && tournamentId.Value > 0)
            {
                tournament = existingTournaments.FirstOrDefault(t => t.Id == tournamentId.Value);
            }
            // Evitar que un torneo zombi (sin partidas activas/pendientes) secuestre la vista principal (una sola consulta SQL, sin N+1)
            if (tournament == null)
            {
                var candidateIds = existingTournaments
                    .Where(t => t.Status == "Semifinal" || t.Status == "Final")
                    .Select(t => t.Id)
                    .ToList();
                var liveTourneyIds = candidateIds.Count > 0
                    ? (await _context.TournamentMatches
                        .Where(m => candidateIds.Contains(m.TournamentId) && (m.Status == "EnJuego" || m.Status == "Pendiente"))
                        .Select(m => m.TournamentId)
                        .Distinct()
                        .ToListAsync()).ToHashSet()
                    : new System.Collections.Generic.HashSet<int>();

                tournament = existingTournaments.LastOrDefault(t => liveTourneyIds.Contains(t.Id)) ?? openRoom;
            }

            var participants = await _context.TournamentParticipants
                .Where(p => p.TournamentId == tournament.Id)
                .OrderBy(p => p.SlotIndex)
                .ToListAsync();

            var matches = await _context.TournamentMatches
                .Where(m => m.TournamentId == tournament.Id)
                .OrderBy(m => m.Round)
                .ThenBy(m => m.MatchIndex)
                .ToListAsync();

            var activeList = existingTournaments
                .Where(t => t.Status != "Finalizado" || t.Id == tournament.Id)
                .OrderBy(t => t.Id)
                .ToList();

            return Ok(new
            {
                tournaments = activeList.Select(tr => new
                {
                    id = tr.Id,
                    name = tr.Name,
                    status = tr.Status,
                    currentParticipants = tr.CurrentParticipants,
                    maxParticipants = tr.MaxParticipants,
                    isFull = tr.CurrentParticipants >= tr.MaxParticipants,
                    scheduledStartVzla = TournamentScheduler.FormatScheduledVzla(tr.ScheduledStartAtUtc)
                }),
                tournament = new
                {
                    id = tournament.Id,
                    name = tournament.Name,
                    isPrivate = tournament.IsPrivate,
                    buyInCoins = tournament.BuyInCoins,
                    maxParticipants = tournament.MaxParticipants,
                    currentParticipants = participants.Count,
                    status = tournament.Status,
                    totalPot = tournament.TotalPot,
                    houseCommission = tournament.HouseCommission,
                    winnerUsername = tournament.WinnerUsername,
                    runnerUpUsername = tournament.RunnerUpUsername,
                    scheduledStartAtUtc = tournament.ScheduledStartAtUtc,
                    scheduledStartVzla = TournamentScheduler.FormatScheduledVzla(tournament.ScheduledStartAtUtc),
                    graceMinutes = TournamentScheduler.GraceMinutes,
                    startedAt = tournament.StartedAt,
                    finishedAt = tournament.FinishedAt
                },
                participants = participants.Select(p => new
                {
                    id = p.Id,
                    userId = p.UserId,
                    username = p.Username,
                    avatarUrl = p.AvatarUrl,
                    slotIndex = p.SlotIndex,
                    isEliminated = p.IsEliminated,
                    eliminatedInRound = p.EliminatedInRound
                }),
                matches = matches.Select(m => new
                {
                    id = m.Id,
                    round = m.Round,
                    matchIndex = m.MatchIndex,
                    playerOneId = m.PlayerOneId,
                    playerOneUsername = m.PlayerOneUsername,
                    playerOneScore = m.PlayerOneScore,
                    playerTwoId = m.PlayerTwoId,
                    playerTwoUsername = m.PlayerTwoUsername,
                    playerTwoScore = m.PlayerTwoScore,
                    winnerId = m.WinnerId,
                    winnerUsername = m.WinnerUsername,
                    status = m.Status,
                    gameId = m.GameId
                })
            });
        }

        [HttpPost("join")]
        public async Task<IActionResult> JoinTournament([FromBody] JoinTournamentDto dto)
        {
            if (dto == null || dto.UserId <= 0)
            {
                return BadRequest(new { message = "Datos de inscripción inválidos." });
            }

            var tournament = await _context.Tournaments.FindAsync(dto.TournamentId);
            if (tournament == null)
            {
                return NotFound(new { message = "Torneo no encontrado." });
            }

            if (tournament.Status != "Inscripciones")
            {
                return BadRequest(new { message = "Las inscripciones para este torneo ya están cerradas." });
            }

            if (tournament.IsPrivate)
            {
                string inputPass = (dto.Password ?? "").Trim();
                if (!string.Equals(inputPass, tournament.Password, StringComparison.OrdinalIgnoreCase))
                {
                    return BadRequest(new { message = "Contraseña de torneo incorrecta. Solicítala al organizador." });
                }
            }

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            var existingParticipant = await _context.TournamentParticipants
                .FirstOrDefaultAsync(p => p.TournamentId == tournament.Id && p.UserId == user.Id);

            if (existingParticipant != null)
            {
                return BadRequest(new { message = "Ya estás inscrito en este torneo." });
            }

            var currentCount = await _context.TournamentParticipants
                .CountAsync(p => p.TournamentId == tournament.Id);

            if (currentCount >= tournament.MaxParticipants)
            {
                return BadRequest(new { message = $"El torneo ya ha alcanzado el cupo máximo de {tournament.MaxParticipants} jugadores." });
            }

            bool usedTicket = false;
            if (dto.UseTicket)
            {
                if (user.TournamentTickets <= 0)
                {
                    return BadRequest(new { message = "No tienes tickets de torneo disponibles en tu cuenta." });
                }
                user.TournamentTickets -= 1;
                usedTicket = true;
            }
            else
            {
                if (user.Coins < tournament.BuyInCoins)
                {
                    return BadRequest(new { message = $"Saldo insuficiente. La entrada requiere {tournament.BuyInCoins} monedas y dispones de {user.Coins}." });
                }
                user.Coins -= tournament.BuyInCoins;
            }

            var participant = new TournamentParticipant
            {
                TournamentId = tournament.Id,
                UserId = user.Id,
                Username = user.Username,
                AvatarUrl = user.AvatarUrl ?? "/avatar.png",
                SlotIndex = currentCount,
                JoinedAt = DateTime.UtcNow
            };

            _context.TournamentParticipants.Add(participant);
            tournament.CurrentParticipants = currentCount + 1;
            tournament.TotalPot = tournament.CurrentParticipants * tournament.BuyInCoins;
            tournament.HouseCommission = (int)Math.Round(tournament.TotalPot * 0.10);
            if (!tournament.ScheduledStartAtUtc.HasValue)
            {
                tournament.ScheduledStartAtUtc = TournamentScheduler.GetNext8PmVzlaUtc();
            }

            await _context.SaveChangesAsync();

            // Notificación push instantánea al Administrador cuando alguien se inscribe al torneo
            if (!user.IsVirtualBot)
            {
                string payMethod = usedTicket ? "🎫 Ticket Gratis" : $"🪙 {tournament.BuyInCoins} monedas";
                _ = _fcmPush.SendToAdminsAsync(
                    $"🏆 Nuevo inscrito en Torneo ({tournament.CurrentParticipants}/{tournament.MaxParticipants})",
                    $"{user.Username} se inscribió en {tournament.Name} usando {payMethod}.",
                    "tournament_join",
                    "/desk",
                    tournament.Id
                );
            }

            int? newOpenTournamentId = null;
            if (tournament.CurrentParticipants >= tournament.MaxParticipants)
            {
                var nextRoom = await EnsureOpenTournamentRoomAsync(tournament);
                newOpenTournamentId = nextRoom.Id;
            }

            string schedLabel = TournamentScheduler.FormatScheduledVzla(tournament.ScheduledStartAtUtc);
            string joinMsg = tournament.CurrentParticipants >= tournament.MaxParticipants
                ? $"¡Inscripción exitosa{(usedTicket ? " con tu Ticket Gratis" : "")}! Cupo completo ({tournament.CurrentParticipants}/{tournament.MaxParticipants}). Inicia {schedLabel} (3 min de gracia). Se habilitó otra sala abierta para nuevos jugadores."
                : $"¡Inscripción exitosa{(usedTicket ? " con tu Ticket Gratis" : "")}! Te avisaremos 15 min antes. Inicio fijo: {schedLabel}.";

            return Ok(new
            {
                message = joinMsg,
                slotIndex = participant.SlotIndex,
                currentParticipants = tournament.CurrentParticipants,
                status = tournament.Status,
                scheduledStartVzla = schedLabel,
                newOpenTournamentId,
                userCoins = user.Coins,
                tournamentTickets = user.TournamentTickets,
                usedTicket
            });
        }

        public class StartTournamentDto
        {
            public int TournamentId { get; set; }
        }

        [HttpPost("start")]
        public async Task<IActionResult> StartTournament([FromBody] StartTournamentDto dto)
        {
            if (!PericonAPI.Classes.AdminSecurity.IsAuthorizedAdmin(Request))
            {
                return Unauthorized(new { message = "Solo el administrador autorizado puede iniciar el torneo." });
            }
            var tournament = await _context.Tournaments.FindAsync(dto.TournamentId);
            if (tournament == null)
            {
                tournament = await _context.Tournaments.OrderByDescending(t => t.Id).FirstOrDefaultAsync();
            }
            if (tournament == null)
            {
                return NotFound(new { message = "No se encontró ningún torneo activo." });
            }

            if (tournament.Status != "Inscripciones")
            {
                return Ok(new
                {
                    message = $"El torneo ya se encuentra en marcha (Fase actual: {tournament.Status}).",
                    status = tournament.Status,
                    tournamentId = tournament.Id
                });
            }

            var (ok, msg, newStatus) = await TournamentScheduler.StartWithExactRulesAsync(
                _context,
                tournament,
                _fcmPush,
                _hubContext,
                createNextDayOnCancel: false,
                DateTime.UtcNow
            );

            if (!ok)
            {
                return BadRequest(new { message = msg, status = newStatus });
            }

            return Ok(new
            {
                message = msg,
                status = newStatus,
                tournamentId = tournament.Id
            });
        }

        [HttpPost("fill-bots")]
        public async Task<IActionResult> FillTournamentWithBots([FromBody] StartTournamentDto? dto)
        {
            if (!PericonAPI.Classes.AdminSecurity.IsAuthorizedAdmin(Request))
            {
                return Unauthorized(new { message = "Solo el administrador autorizado puede agregar bots de prueba." });
            }

            Tournament? tournament = null;
            if (dto != null && dto.TournamentId > 0)
            {
                tournament = await _context.Tournaments.FindAsync(dto.TournamentId);
            }
            tournament ??= await _context.Tournaments.OrderByDescending(t => t.Id).FirstOrDefaultAsync();

            if (tournament == null)
            {
                return NotFound(new { message = "No se encontró ningún torneo activo." });
            }

            if (tournament.Status != "Inscripciones")
            {
                return BadRequest(new { message = $"No se pueden agregar bots porque el torneo ya está en fase: {tournament.Status}." });
            }

            var existing = await _context.TournamentParticipants
                .Where(p => p.TournamentId == tournament.Id)
                .OrderBy(p => p.SlotIndex)
                .ToListAsync();

            int needed = tournament.MaxParticipants - existing.Count;
            if (needed <= 0)
            {
                return BadRequest(new { message = "El torneo ya está completo." });
            }

            // En modo prueba dejamos 1 cupo si todavía no hay ningún humano para que el Admin pueda inscribirse,
            // o rellenamos exactamente hasta 3 bots máximo si hay 0 inscritos.
            int humanCount = existing.Count;
            int maxBotsToAdd = (humanCount == 0 && needed >= 4) ? 3 : needed;

            var existingUserIds = existing.Select(p => p.UserId).ToHashSet();
            var availableBots = await _context.Users
                .Where(u => u.IsVirtualBot && u.IsActive && !existingUserIds.Contains(u.Id))
                .OrderBy(u => u.Id)
                .Take(maxBotsToAdd)
                .ToListAsync();

            if (availableBots.Count == 0)
            {
                return BadRequest(new { message = "No hay bots virtuales activos disponibles en la base de datos." });
            }

            int nextSlot = existing.Count;
            foreach (var bot in availableBots)
            {
                _context.TournamentParticipants.Add(new TournamentParticipant
                {
                    TournamentId = tournament.Id,
                    UserId = bot.Id,
                    Username = bot.Username,
                    AvatarUrl = bot.AvatarUrl ?? "/avatar.png",
                    SlotIndex = nextSlot++,
                    JoinedAt = DateTime.UtcNow
                });
            }

            tournament.CurrentParticipants = nextSlot;
            tournament.TotalPot = tournament.CurrentParticipants * tournament.BuyInCoins;
            tournament.HouseCommission = (int)Math.Round(tournament.TotalPot * 0.10);

            await _context.SaveChangesAsync();

            // Si ya se completó el cupo (ej: 1 humano + 3 bots), arrancar llaves con las reglas oficiales y notificaciones
            if (tournament.CurrentParticipants >= tournament.MaxParticipants)
            {
                var (ok, startMsg, newStatus) = await TournamentScheduler.StartWithExactRulesAsync(
                    _context,
                    tournament,
                    _fcmPush,
                    _hubContext,
                    createNextDayOnCancel: false,
                    DateTime.UtcNow
                );
                await EnsureOpenTournamentRoomAsync(tournament);

                return Ok(new
                {
                    message = ok
                        ? $"Se agregaron {availableBots.Count} bot(s). {startMsg}"
                        : startMsg,
                    addedBots = availableBots.Select(b => b.Username).ToList(),
                    status = newStatus,
                    currentParticipants = tournament.CurrentParticipants
                });
            }

            return Ok(new
            {
                message = $"Se agregaron {availableBots.Count} bot(s) de prueba ({string.Join(", ", availableBots.Select(b => b.Username))}). Ahora inscríbete en el torneo para jugar.",
                addedBots = availableBots.Select(b => b.Username).ToList(),
                status = tournament.Status,
                currentParticipants = tournament.CurrentParticipants
            });
        }

        private async Task AutoResolveBotVsBotMatchesAsync(int tournamentId)
        {
            var botIds = await _context.Users
                .Where(u => u.IsVirtualBot)
                .Select(u => u.Id)
                .ToListAsync();
            var botSet = botIds.ToHashSet();

            var matches = await _context.TournamentMatches
                .Where(m => m.TournamentId == tournamentId && m.Round == "Semifinal" && m.Status == "EnJuego")
                .ToListAsync();

            var finalMatch = await _context.TournamentMatches
                .FirstOrDefaultAsync(m => m.TournamentId == tournamentId && m.Round == "Final");

            var tournament = await _context.Tournaments.FindAsync(tournamentId);
            bool changed = false;
            var rng = new Random();

            foreach (var m in matches)
            {
                if (m.PlayerOneId.HasValue && m.PlayerTwoId.HasValue &&
                    botSet.Contains(m.PlayerOneId.Value) && botSet.Contains(m.PlayerTwoId.Value))
                {
                    bool p1Wins = rng.Next(2) == 0;
                    int winId = p1Wins ? m.PlayerOneId.Value : m.PlayerTwoId.Value;
                    string winName = p1Wins ? (m.PlayerOneUsername ?? "Bot") : (m.PlayerTwoUsername ?? "Bot");
                    int loseId = p1Wins ? m.PlayerTwoId.Value : m.PlayerOneId.Value;

                    m.WinnerId = winId;
                    m.WinnerUsername = winName;
                    m.Status = "Finalizado";
                    m.UpdatedAt = DateTime.UtcNow;

                    var loserPart = await _context.TournamentParticipants
                        .FirstOrDefaultAsync(p => p.TournamentId == tournamentId && p.UserId == loseId);
                    if (loserPart != null)
                    {
                        loserPart.IsEliminated = true;
                        loserPart.EliminatedInRound = "Semifinal";
                    }

                    if (finalMatch != null)
                    {
                        if (m.MatchIndex == 0)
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
                            finalMatch.MatchOpenedAtUtc = DateTime.UtcNow;
                            finalMatch.UpdatedAt = DateTime.UtcNow;
                            tournament.Status = "Final";
                        }
                    }

                    changed = true;
                }
            }

            if (changed)
            {
                await _context.SaveChangesAsync();
            }
        }

        [HttpPost("reset-pilot")]
        public async Task<IActionResult> ResetPilotTournament([FromQuery] string? key)
        {
            if (!PericonAPI.Classes.AdminSecurity.IsAuthorizedAdmin(Request))
            {
                return Unauthorized(new { message = "Solo el administrador autorizado puede reiniciar torneos." });
            }

            var oldTournaments = await _context.Tournaments.ToListAsync();
            var oldParticipants = await _context.TournamentParticipants.ToListAsync();
            var oldMatches = await _context.TournamentMatches.ToListAsync();

            // Reembolsar monedas de inscripción a los jugadores de torneos no finalizados
            int refundedUsers = 0;
            int refundedCoinsTotal = 0;
            var tourneyById = oldTournaments.ToDictionary(t => t.Id);

            foreach (var p in oldParticipants)
            {
                if (tourneyById.TryGetValue(p.TournamentId, out var t) && t.Status != "Finalizado" && t.BuyInCoins > 0)
                {
                    var dbUser = await _context.Users.FindAsync(p.UserId);
                    if (dbUser != null && !dbUser.IsVirtualBot)
                    {
                        dbUser.Coins += t.BuyInCoins;
                        refundedUsers++;
                        refundedCoinsTotal += t.BuyInCoins;
                    }
                }
            }

            _context.TournamentParticipants.RemoveRange(oldParticipants);
            _context.TournamentMatches.RemoveRange(oldMatches);
            _context.Tournaments.RemoveRange(oldTournaments);

            var newTournament = new Tournament
            {
                Name = "Torneo Diario El Pericón (8:00 PM)",
                IsPrivate = false,
                Password = "",
                BuyInCoins = 1000,
                MaxParticipants = 4,
                CurrentParticipants = 0,
                Status = "Inscripciones",
                TotalPot = 4000,
                HouseCommission = 400,
                CreatedAt = DateTime.UtcNow,
                ScheduledStartAtUtc = TournamentScheduler.GetNext8PmVzlaUtc(),
                ReminderSent = false
            };

            _context.Tournaments.Add(newTournament);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = refundedUsers > 0
                    ? $"Torneo reiniciado. Se reembolsaron {refundedCoinsTotal} monedas a {refundedUsers} jugador(es)."
                    : "Torneo piloto reiniciado exitosamente para nuevas pruebas.",
                tournamentId = newTournament.Id,
                refundedUsers,
                refundedCoinsTotal
            });
        }
    }
}
