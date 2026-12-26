using Microsoft.EntityFrameworkCore;
using PericonAPI.Models;

namespace PericonAPI.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<User> Users { get; set; }
        public DbSet<PaymentRecharge> PaymentRecharges { get; set; }
        public DbSet<PaymentWithdrawal> PaymentWithdrawals { get; set; }
        public DbSet<MatchBetRecord> MatchBetRecords { get; set; }
        public DbSet<BotMatchRecord> BotMatchRecords { get; set; }
        public DbSet<PromoCode> PromoCodes { get; set; }
        public DbSet<PromoCodeRedemption> PromoCodeRedemptions { get; set; }
        public DbSet<AppErrorLog> AppErrorLogs { get; set; }
        public DbSet<SystemAnnouncement> SystemAnnouncements { get; set; }
        public DbSet<PlayerFeedback> PlayerFeedbacks { get; set; }
        public DbSet<SystemSetting> SystemSettings { get; set; }
        public DbSet<Tournament> Tournaments { get; set; }
        public DbSet<TournamentParticipant> TournamentParticipants { get; set; }
        public DbSet<TournamentMatch> TournamentMatches { get; set; }
        public DbSet<TournamentTicketInvite> TournamentTicketInvites { get; set; }
        public DbSet<ReferralRecord> ReferralRecords { get; set; }
        public DbSet<EmailVerificationCode> EmailVerificationCodes { get; set; }
        public DbSet<DailyLeaderboardReward> DailyLeaderboardRewards { get; set; }
        public DbSet<PlatformExpense> PlatformExpenses { get; set; }
        public DbSet<AffiliatePartner> AffiliatePartners { get; set; }
        public DbSet<AffiliatePayout> AffiliatePayouts { get; set; }
        public DbSet<DevicePushToken> DevicePushTokens { get; set; }
        public DbSet<ActiveMatchSnapshot> ActiveMatchSnapshots { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<User>(entity =>
            {
                entity.HasIndex(u => u.Username).IsUnique();
                entity.HasIndex(u => u.Email).IsUnique();
            });

            modelBuilder.Entity<AffiliatePartner>(entity =>
            {
                entity.HasIndex(a => a.Code).IsUnique();
            });

            modelBuilder.Entity<DevicePushToken>(entity =>
            {
                entity.HasIndex(d => d.FcmToken).IsUnique();
            });

            modelBuilder.Entity<ActiveMatchSnapshot>(entity =>
            {
                entity.HasIndex(s => s.MatchKey).IsUnique();
            });
        }
    }
}
