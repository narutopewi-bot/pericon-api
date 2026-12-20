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

            return Ok(new
            {
                message = "¡Torneo iniciado exitosamente! Las mesas están listas para jugar.",
                status = tournament.Status,
                tournamentId = tournament.Id,
                participantsCount = participants.Count
            });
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
                    if (dbUser != null)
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
