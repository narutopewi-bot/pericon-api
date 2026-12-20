using System;
using System.ComponentModel.DataAnnotations;

namespace PericonAPI.Models
{
    public class DevicePushToken
    {
        public int Id { get; set; }

        public int? UserId { get; set; }

        [MaxLength(100)]
        public string Username { get; set; } = string.Empty;

        public bool IsAdmin { get; set; } = false;

        [Required]
        [MaxLength(512)]
        public string FcmToken { get; set; } = string.Empty;

        [MaxLength(128)]
        public string? DeviceId { get; set; }

        [MaxLength(20)]
        public string Platform { get; set; } = "android";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
