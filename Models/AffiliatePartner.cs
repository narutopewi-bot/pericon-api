using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace PericonAPI.Models
{
    public class AffiliatePartner
    {
        [Key]
        public int Id { get; set; }

        [Required]
        [MaxLength(30)]
        public string Code { get; set; } = string.Empty;

        [Required]
        [MaxLength(120)]
        public string BusinessName { get; set; } = string.Empty;

        [MaxLength(40)]
        public string Category { get; set; } = "Restaurante";

        [MaxLength(100)]
        public string? OwnerName { get; set; }

        [MaxLength(30)]
        public string? PhoneNumber { get; set; }

        [MaxLength(100)]
        public string? BankName { get; set; }

        [MaxLength(20)]
        public string? Cedula { get; set; }

        public int BonusCoinsReward { get; set; } = 100;

        [Column(TypeName = "decimal(5,4)")]
        public decimal CommissionRate { get; set; } = 0.20m;

        [Required]
        [MaxLength(64)]
        public string AccessToken { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Notes { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    public class AffiliatePayout
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int AffiliatePartnerId { get; set; }

        [ForeignKey("AffiliatePartnerId")]
        public AffiliatePartner? AffiliatePartner { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal AmountBs { get; set; }

        [MaxLength(80)]
        public string? Reference { get; set; }

        [MaxLength(300)]
        public string? Notes { get; set; }

        public DateTime PaidAt { get; set; } = DateTime.UtcNow;

        [MaxLength(60)]
        public string? CreatedBy { get; set; }
    }
}
