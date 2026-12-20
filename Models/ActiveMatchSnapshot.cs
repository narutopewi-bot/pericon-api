using System;
using System.ComponentModel.DataAnnotations;

namespace PericonAPI.Models
{
    public class ActiveMatchSnapshot
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(128)]
        public string MatchKey { get; set; } = string.Empty;

        [Required]
        [MaxLength(20)]
        public string MatchType { get; set; } = "1v1"; // "1v1", "r1v1", "r2v2", "solitaire"

        [Required]
        public string PayloadJson { get; set; } = string.Empty;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
