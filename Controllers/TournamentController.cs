using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PericonAPI.Data;
using PericonAPI.Models;

namespace PericonAPI.Controllers
{
    [ApiController]
    [Route("api/tournaments")]
    public class TournamentController : ControllerBase
    {
        private readonly AppDbContext _context;

        public TournamentController(AppDbContext context)
        {
            _context = context;
        }

        public class JoinTournamentDto
        {
            public int TournamentId { get; set; }
            public int UserId { get; set; }
            public string? Password { get; set; }
        }

        public class CreateTournamentDto
        {
            public string Name { get; set; } = "Torneo Piloto Casona";
            public bool IsPrivate { get; set; } = true;
            public string Password { get; set; } = "PERICON2026";
            public int BuyInCoins { get; set; } = 50;
            public int MaxParticipants { get; set; } = 4;
        }

        [HttpGet("active")]
        public async Task<IActionResult> GetActiveTournament()
        {
            var tournament = await _context.Tournaments
                .OrderByDescending(t => t.Id)
                .FirstOrDefaultAsync();

            if (tournament == null)
            {
                tournament = new Tournament
                {
                    Name = "Torneo Piloto Casona (Privado)",
                    IsPrivate = true,
                    Password = "PERICON2026",
                    BuyInCoins = 50,
                    MaxParticipants = 4,
                    CurrentParticipants = 0,
                    Status = "Inscripciones",
                    TotalPot = 200,
                    HouseCommission = 20,
                    CreatedAt = DateTime.UtcNow
                };
                _context.Tournaments.Add(tournament);
                await _context.SaveChangesAsync();
            }
            else if (tournament.Status == "Inscripciones" && tournament.MaxParticipants == 8)
            {
                var pCount = await _context.TournamentParticipants.CountAsync(p => p.TournamentId == tournament.Id);
                if (pCount == 0)
                {
                    tournament.MaxParticipants = 4;
                    tournament.TotalPot = 4 * tournament.BuyInCoins;
                    tournament.HouseCommission = (int)Math.Round(tournament.TotalPot * 0.10);
                    await _context.SaveChangesAsync();
                }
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

            return Ok(new
            {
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

            if (user.Coins < tournament.BuyInCoins)
            {
                return BadRequest(new { message = $"Saldo insuficiente. La entrada requiere {tournament.BuyInCoins} monedas y dispones de {user.Coins}." });
            }

            user.Coins -= tournament.BuyInCoins;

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

            // Si se completa el cupo de jugadores, inicializar el bracket
            if (tournament.CurrentParticipants == tournament.MaxParticipants)
            {
                var allParticipants = await _context.TournamentParticipants
                    .Where(p => p.TournamentId == tournament.Id)
                    .OrderBy(p => p.SlotIndex)
                    .ToListAsync();
                allParticipants.Add(participant);

                tournament.StartedAt = DateTime.UtcNow;

                if (tournament.MaxParticipants == 4)
                {
                    // Torneo de 4 Jugadores: Inicia directamente en Semifinales
                    tournament.Status = "Semifinal";

                    // Semifinales (2 partidas para 4 jugadores)
                    for (int i = 0; i < 2; i++)
                    {
                        var p1 = allParticipants[i * 2];
                        var p2 = allParticipants[i * 2 + 1];

                        _context.TournamentMatches.Add(new TournamentMatch
                        {
                            TournamentId = tournament.Id,
                            Round = "Semifinal",
                            MatchIndex = i,
                            PlayerOneId = p1.UserId,
                            PlayerOneUsername = p1.Username,
                            PlayerTwoId = p2.UserId,
                            PlayerTwoUsername = p2.Username,
                            Status = "EnJuego",
                            UpdatedAt = DateTime.UtcNow
                        });
                    }

                    // Gran Final (1 partida vacía esperando ganadores de Semifinales)
                    _context.TournamentMatches.Add(new TournamentMatch
                    {
                        TournamentId = tournament.Id,
                        Round = "Final",
                        MatchIndex = 0,
                        Status = "Pendiente",
                        UpdatedAt = DateTime.UtcNow
                    });
                }
                else
                {
                    // Torneo de 8 Jugadores: Inicia en Cuartos de Final
                    tournament.Status = "Cuartos";

                    // Cuartos de Final (4 partidas)
                    for (int i = 0; i < 4; i++)
                    {
                        var p1 = allParticipants[i * 2];
                        var p2 = allParticipants[i * 2 + 1];

                        _context.TournamentMatches.Add(new TournamentMatch
                        {
                            TournamentId = tournament.Id,
                            Round = "Cuartos",
                            MatchIndex = i,
                            PlayerOneId = p1.UserId,
                            PlayerOneUsername = p1.Username,
                            PlayerTwoId = p2.UserId,
                            PlayerTwoUsername = p2.Username,
                            Status = "EnJuego",
                            UpdatedAt = DateTime.UtcNow
                        });
                    }

                    // Semifinales (2 partidas vacías esperando ganadores)
                    for (int i = 0; i < 2; i++)
                    {
                        _context.TournamentMatches.Add(new TournamentMatch
                        {
                            TournamentId = tournament.Id,
                            Round = "Semifinal",
                            MatchIndex = i,
                            Status = "Pendiente",
                            UpdatedAt = DateTime.UtcNow
                        });
                    }

                    // Gran Final (1 partida vacía)
                    _context.TournamentMatches.Add(new TournamentMatch
                    {
                        TournamentId = tournament.Id,
                        Round = "Final",
                        MatchIndex = 0,
                        Status = "Pendiente",
                        UpdatedAt = DateTime.UtcNow
                    });
                }
            }

            await _context.SaveChangesAsync();

            // Si el torneo se llenó con bots de prueba, auto-resolver cruces Bot vs Bot
            if (tournament.Status == "Semifinal")
            {
                await AutoResolveBotVsBotMatchesAsync(tournament.Id);
            }

            return Ok(new
            {
                message = "¡Inscripción exitosa al torneo!",
                slotIndex = participant.SlotIndex,
                currentParticipants = tournament.CurrentParticipants,
                status = tournament.Status,
                userCoins = user.Coins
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

            var participants = await _context.TournamentParticipants
                .Where(p => p.TournamentId == tournament.Id)
                .OrderBy(p => p.SlotIndex)
                .ToListAsync();

            if (participants.Count < 2)
            {
                return BadRequest(new { message = $"Se requieren al menos 2 jugadores para iniciar. Actualmente hay {participants.Count} inscritos." });
            }

            tournament.StartedAt = DateTime.UtcNow;

            // Limpiar partidas pendientes previas si existieran
            var existingMatches = await _context.TournamentMatches.Where(m => m.TournamentId == tournament.Id).ToListAsync();
            _context.TournamentMatches.RemoveRange(existingMatches);

            if (participants.Count >= 4)
            {
                tournament.Status = "Semifinal";
                tournament.MaxParticipants = 4;

                // Semifinales (2 partidas para 4 jugadores)
                for (int i = 0; i < 2; i++)
                {
                    var p1 = participants[i * 2];
                    var p2 = participants[i * 2 + 1];

                    _context.TournamentMatches.Add(new TournamentMatch
                    {
                        TournamentId = tournament.Id,
                        Round = "Semifinal",
                        MatchIndex = i,
                        PlayerOneId = p1.UserId,
                        PlayerOneUsername = p1.Username,
                        PlayerTwoId = p2.UserId,
                        PlayerTwoUsername = p2.Username,
                        Status = "EnJuego",
                        UpdatedAt = DateTime.UtcNow
                    });
                }

                // Gran Final
                _context.TournamentMatches.Add(new TournamentMatch
                {
                    TournamentId = tournament.Id,
                    Round = "Final",
                    MatchIndex = 0,
                    Status = "Pendiente",
                    UpdatedAt = DateTime.UtcNow
                });
            }
            else if (participants.Count == 3)
            {
                // 3 Jugadores: participants[0] recibe pase directo (BYE) a la Final (PlayerTwo,
                // para que el ganador de la Semifinal MatchIndex=0 llene PlayerOne automáticamente en MessagingHub).
                tournament.Status = "Semifinal";
                tournament.MaxParticipants = 3;

                _context.TournamentMatches.Add(new TournamentMatch
                {
                    TournamentId = tournament.Id,
                    Round = "Semifinal",
                    MatchIndex = 0,
                    PlayerOneId = participants[1].UserId,
                    PlayerOneUsername = participants[1].Username,
                    PlayerTwoId = participants[2].UserId,
                    PlayerTwoUsername = participants[2].Username,
                    Status = "EnJuego",
                    UpdatedAt = DateTime.UtcNow
                });

                _context.TournamentMatches.Add(new TournamentMatch
                {
                    TournamentId = tournament.Id,
                    Round = "Final",
                    MatchIndex = 0,
                    PlayerTwoId = participants[0].UserId,
                    PlayerTwoUsername = participants[0].Username,
                    Status = "Pendiente",
                    UpdatedAt = DateTime.UtcNow
                });
            }
            else
            {
                // 2 Jugadores: Cruce directo a la Gran Final
                tournament.Status = "Final";
                tournament.MaxParticipants = 2;

                _context.TournamentMatches.Add(new TournamentMatch
                {
                    TournamentId = tournament.Id,
                    Round = "Final",
                    MatchIndex = 0,
                    PlayerOneId = participants[0].UserId,
                    PlayerOneUsername = participants[0].Username,
                    PlayerTwoId = participants[1].UserId,
                    PlayerTwoUsername = participants[1].Username,
                    Status = "EnJuego",
                    UpdatedAt = DateTime.UtcNow
                });
            }

            await _context.SaveChangesAsync();

            // Si alguna semifinal es Bot vs Bot, resolverla automáticamente para que el bot ganador avance a la Final
            await AutoResolveBotVsBotMatchesAsync(tournament.Id);

            return Ok(new
            {
                message = "¡Torneo iniciado exitosamente! Las mesas están listas para jugar.",
                status = tournament.Status,
                tournamentId = tournament.Id,
                participantsCount = participants.Count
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

            // Si ya se completó el cupo (ej: 1 humano + 3 bots), arrancar llaves automáticamente
            if (tournament.CurrentParticipants >= tournament.MaxParticipants)
            {
                var allParticipants = await _context.TournamentParticipants
                    .Where(p => p.TournamentId == tournament.Id)
                    .OrderBy(p => p.SlotIndex)
                    .ToListAsync();

                var oldMatches = await _context.TournamentMatches.Where(m => m.TournamentId == tournament.Id).ToListAsync();
                _context.TournamentMatches.RemoveRange(oldMatches);

                tournament.Status = "Semifinal";
                tournament.StartedAt = DateTime.UtcNow;

                for (int i = 0; i < 2 && (i * 2 + 1) < allParticipants.Count; i++)
                {
                    var p1 = allParticipants[i * 2];
                    var p2 = allParticipants[i * 2 + 1];
                    _context.TournamentMatches.Add(new TournamentMatch
                    {
                        TournamentId = tournament.Id,
                        Round = "Semifinal",
                        MatchIndex = i,
                        PlayerOneId = p1.UserId,
                        PlayerOneUsername = p1.Username,
                        PlayerTwoId = p2.UserId,
                        PlayerTwoUsername = p2.Username,
                        Status = "EnJuego",
                        UpdatedAt = DateTime.UtcNow
                    });
                }

                _context.TournamentMatches.Add(new TournamentMatch
                {
                    TournamentId = tournament.Id,
                    Round = "Final",
                    MatchIndex = 0,
                    Status = "Pendiente",
                    UpdatedAt = DateTime.UtcNow
                });

                await _context.SaveChangesAsync();
                await AutoResolveBotVsBotMatchesAsync(tournament.Id);

                return Ok(new
                {
                    message = $"Se agregaron {availableBots.Count} bot(s) y el torneo arrancó. ¡Ya puedes entrar a tu mesa!",
                    addedBots = availableBots.Select(b => b.Username).ToList(),
                    status = tournament.Status,
                    currentParticipants = tournament.CurrentParticipants
                });
            }

            return Ok(new
            {
                message = $"Se agregaron {availableBots.Count} bot(s) de prueba ({string.Join(", ", availableBots.Select(b => b.Username))}). Ahora inscríbete con la clave del torneo para jugar.",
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
                Name = "Torneo Piloto Casona (Privado)",
                IsPrivate = true,
                Password = "PERICON2026",
                BuyInCoins = 50,
                MaxParticipants = 4,
                CurrentParticipants = 0,
                Status = "Inscripciones",
                TotalPot = 200,
                HouseCommission = 20,
                CreatedAt = DateTime.UtcNow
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
