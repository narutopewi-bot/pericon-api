using System.ComponentModel.DataAnnotations;

namespace PericonAPI.Models
{
    public class RegisterDto
    {
        [Required(ErrorMessage = "El nombre de usuario es requerido")]
        [StringLength(50, MinimumLength = 3, ErrorMessage = "El nombre debe tener entre 3 y 50 caracteres")]
        public string Username { get; set; } = string.Empty;

        [Required(ErrorMessage = "El correo es requerido")]
        [EmailAddress(ErrorMessage = "El correo no es válido")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "La contraseña es requerida")]
        [StringLength(100, MinimumLength = 6, ErrorMessage = "La contraseña debe tener al menos 6 caracteres")]
        public string Password { get; set; } = string.Empty;

        [MaxLength(30)]
        public string? PhoneNumber { get; set; }
        public string? Phone { get; set; }

        [MaxLength(20)]
        public string? Cedula { get; set; }

        [MaxLength(100)]
        public string? BankName { get; set; }

        [MaxLength(128)]
        public string? DeviceFingerprint { get; set; }

        public string? BirthDate { get; set; }

        public string? VerificationCode { get; set; }

        [MaxLength(50)]
        public string? PromoCode { get; set; }
    }

    public class LoginDto
    {
        [Required(ErrorMessage = "El correo o usuario es requerido")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "La contraseña es requerida")]
        public string Password { get; set; } = string.Empty;

        [MaxLength(128)]
        public string? DeviceFingerprint { get; set; }
    }

    public class GoogleAuthDto
    {
        public string? Credential { get; set; }
        public string? AccessToken { get; set; }
        public string? Email { get; set; }
        public string? Name { get; set; }
        public string? Picture { get; set; }

        [MaxLength(128)]
        public string? DeviceFingerprint { get; set; }

        [MaxLength(50)]
        public string? PromoCode { get; set; }
    }

    public class AuthResponseDto
    {
        public int Id { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public int Coins { get; set; }
        public int BonusCoins { get; set; }
        public int RetirableCoins { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public double WinRate { get; set; }
        public string Level { get; set; } = string.Empty;
        public int Experience { get; set; }
        public string? AvatarUrl { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Cedula { get; set; }
        public string? BankName { get; set; }
        public bool IsDeviceAlreadyUsed { get; set; } = false;
        public string Message { get; set; } = string.Empty;
    }

    public class ResetPasswordDto
    {
        [Required(ErrorMessage = "El correo o usuario es requerido")]
        public string Identifier { get; set; } = string.Empty;

        [Required(ErrorMessage = "El número de WhatsApp es requerido")]
        public string PhoneNumber { get; set; } = string.Empty;

        [Required(ErrorMessage = "La nueva contraseña es requerida")]
        [StringLength(100, MinimumLength = 6, ErrorMessage = "La contraseña debe tener al menos 6 caracteres")]
        public string NewPassword { get; set; } = string.Empty;
    }

    public class AdminResetPasswordDto
    {
        [Required(ErrorMessage = "La nueva contraseña es requerida")]
        [StringLength(100, MinimumLength = 6, ErrorMessage = "La contraseña debe tener al menos 6 caracteres")]
        public string NewPassword { get; set; } = string.Empty;
    }
}
