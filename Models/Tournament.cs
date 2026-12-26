using System;
using System.ComponentModel.DataAnnotations;

namespace PericonAPI.Models
{
    public class Tournament
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(100)]
        public string Name { get; set; } = "Torneo Diario El Pericón";

        public bool IsPrivate { get; set; } = false;

        [MaxLength(50)]
        public string Password { get; set; } = "";

        public int BuyInCoins { get; set; } = 1000;

        public int MaxParticipants { get; set; } = 4;

        public int CurrentParticipants { get; set; } = 0;

        [MaxLength(30)]
        public string Status { get; set; } = "Inscripciones"; // Inscripciones, Semifinal, Final, Finalizado

        public int TotalPot { get; set; } = 0;

        public int HouseCommission { get; set; } = 0;

        public int? WinnerUserId { get; set; }

        [MaxLength(50)]
        public string? WinnerUsername { get; set; }

        public int? RunnerUpUserId { get; set; }

        [MaxLength(50)]
        public string? RunnerUpUsername { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? ScheduledStartAtUtc { get; set; }

        public bool ReminderSent { get; set; } = false;

        public DateTime? StartedAt { get; set; }

        public DateTime? FinishedAt { get; set; }
    }

    public class TournamentParticipant
    {
        [Key]
        public int Id { get; set; }

        public int TournamentId { get; set; }

        public int UserId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Username { get; set; } = string.Empty;

        public string? AvatarUrl { get; set; }

        public int SlotIndex { get; set; } // 0..3 (o 0..7)

        public bool IsEliminated { get; set; } = false;

        [MaxLength(30)]
        public string? EliminatedInRound { get; set; }

        public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    }

    public class TournamentMatch
    {
        [Key]
        public int Id { get; set; }

        public int TournamentId { get; set; }

        [Required]
        [MaxLength(30)]
        public string Round { get; set; } = "Semifinal"; // Semifinal, Final, Cuartos

        public int MatchIndex { get; set; } // Semis: 0..1, Final: 0 (Cuartos: 0..3)

        public int? PlayerOneId { get; set; }

        [MaxLength(50)]
        public string? PlayerOneUsername { get; set; }

        public int PlayerOneScore { get; set; } = 0;

        public int? PlayerTwoId { get; set; }

        [MaxLength(50)]
        public string? PlayerTwoUsername { get; set; }

        public int PlayerTwoScore { get; set; } = 0;

        public int? WinnerId { get; set; }

        [MaxLength(50)]
        public string? WinnerUsername { get; set; }

        [MaxLength(30)]
        public string Status { get; set; } = "Pendiente"; // Pendiente, EnJuego, Finalizada

        public int? GameId { get; set; }

        public DateTime? MatchOpenedAtUtc { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    public class TournamentTicketInvite
    {
        [Key]
        public int Id { get; set; }

        public int UserId { get; set; }

        [Required]
        [MaxLength(50)]
        public string Username { get; set; } = string.Empty;

        public int? TournamentId { get; set; }

        [MaxLength(100)]
        public string TournamentName { get; set; } = "Torneo Diario (8:00 PM)";

        [Required]
        [MaxLength(20)]
        public string Status { get; set; } = "Pendiente"; // Pendiente, Aceptado, Rechazado, Vencido

        [MaxLength(120)]
        public string Reason { get; set; } = "Invitación para jugar HOY";

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime ExpiresAtUtc { get; set; }

        public DateTime? RespondedAtUtc { get; set; }
    }
}
