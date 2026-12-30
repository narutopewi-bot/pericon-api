using Microsoft.AspNetCore.SignalR;

using Microsoft.EntityFrameworkCore;

using Microsoft.Extensions.DependencyInjection;

using PericonAPI.Classes;

using PericonAPI.Data;

using PericonAPI.Models;

using static System.Runtime.InteropServices.JavaScript.JSType;



namespace PericonAPI.Hubs

{

    public class GamePlayer

    {

        public string Id { get; set; }

        public string Name { get; set; }

        public string Email { get; set; }

        public int Coins { get; set; }

        public bool Active { get; set; }



        public GamePlayer() 

        {

            Id = ""; Name = ""; Email = ""; Coins = 0; Active = false;

        }



        public GamePlayer(string Id, string Name, string Email)

        {

            this.Id = Id; this.Name = Name; this.Email = Email; this.Coins = 0; Active = true;

        }



        public override string ToString()

        {

            return this.Id + " " + this.Name + " " + this.Email + " " + this.Coins.ToString();

        }



    }



    public class Player

    {

        public string Name { get; set; }

        public string Id { get; set; }



        public Player(string name, string id)

        {

            Name = name; Id = id;

        }

    }



    public class GameMessage

    {

        public int game { get; set; }

        public int order { get; set; }

        public string content { get; set; } = string.Empty;



        public override string ToString()

        {

            string output = game.ToString() + ":" + order.ToString() + ":" + content;

            return output;

        }

    }



    public static class GameLogger

    {

        private static readonly object _fileLock = new object();

        private static readonly string _logDir = Path.Combine(AppContext.BaseDirectory, "logs");

        private static readonly string _logPath = Path.Combine(AppContext.BaseDirectory, "logs", "game_events.log");



        public static void Log(int gameId, string action, string details)

        {

            string line = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}] [Game:{gameId}] [{action}] {details}";

            Console.WriteLine(line);

            try

            {

                lock (_fileLock)

                {

                    if (!Directory.Exists(_logDir)) Directory.CreateDirectory(_logDir);

                    File.AppendAllText(_logPath, line + Environment.NewLine);

                }

            }

            catch { }

        }

    }



    public partial class MessagingHub : Hub

    {

        private readonly IServiceScopeFactory _scopeFactory;

        private readonly IHubContext<MessagingHub> _hubContext;

        private static IHubContext<MessagingHub>? _staticHubContext;

        private static IServiceScopeFactory? _staticScopeFactory;

        private static System.Threading.Timer? _gameScavengerTimer;

        private static System.Threading.Timer? _matchmakingBotTimer;

        private static System.Threading.Timer? _botDailyRotateTimer;

        private static readonly object _scavengerLock = new object();



        public static void SetHubContext(IHubContext<MessagingHub> context)

        {

            _staticHubContext = context;

        }



        public static void InitializeScavenger(IHubContext<MessagingHub> context, IServiceScopeFactory scopeFactory)

        {

            _staticHubContext = context;

            _staticScopeFactory = scopeFactory;

            StartScavenger();

        }



        public static void StartScavenger()

        {

            lock (_scavengerLock)

            {

                if (_gameScavengerTimer == null)

                {

                    _gameScavengerTimer = new System.Threading.Timer(ScavengeAbandonedGames, null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(10));

                    Console.WriteLine("[GameScavenger] Centinela automático de partidas 1vs1 iniciado (revisión cada 10s).");

                }

                if (_matchmakingBotTimer == null)

                {

                    _matchmakingBotTimer = new System.Threading.Timer(ProcessMatchmakingQueueWithBots, null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(2));

                    Console.WriteLine("[MatchmakingBots] Centinela de bots virtuales 1vs1 iniciado (revisión de cola cada 2s).");

                }

                if (_botDailyRotateTimer == null)

                {

                    _botDailyRotateTimer = new System.Threading.Timer(CheckBotDailyNameRotation, null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5));

                    Console.WriteLine("[BotNameRotator] Centinela de rotación diaria (cada 24h) iniciado (revisión cada 5 min).");

                }

                StartSnapshotTimer();

            }

        }

        private static async void CheckBotDailyNameRotation(object? state)
        {
            if (_staticScopeFactory == null) return;
            try
            {
                using var scope = _staticScopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await BotNameRotator.EnsureDailyRotationAsync(db, force: false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[BotNameRotator Timer Error] {ex.Message}");
            }
        }



        public MessagingHub(IServiceScopeFactory scopeFactory, IHubContext<MessagingHub> hubContext)

        {

            _scopeFactory = scopeFactory;

            _hubContext = hubContext;

            _staticHubContext = hubContext;

            _staticScopeFactory = scopeFactory;

            StartScavenger();

        }



        private static List<GamePlayOneVsOne> games = new List<GamePlayOneVsOne>();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> _botActingGames = new(); 

        private static List<GamePlayTwoVsTwo> games2vs2 = new List<GamePlayTwoVsTwo>(); 



        private GamePlayOneVsOne example = new GamePlayOneVsOne(1);



        private static List<GamePlayer> users = new List<GamePlayer>();



        public class MatchQueueItem

        {

            public string ConnectionId { get; set; } = string.Empty;

            public string UserId { get; set; } = string.Empty;

            public string PlayerName { get; set; } = string.Empty;

            public string AvatarUrl { get; set; } = string.Empty;

            public string Mode { get; set; } = "1 vs 1";

            public int Bet { get; set; } = 200;

            public DateTime EnqueuedAt { get; set; } = DateTime.UtcNow;

            public int TargetBotWaitSeconds { get; set; } = Random.Shared.Next(30, 41);

        }



        public class Seat2v2

        {

            public int SeatIndex { get; set; } // 0 = P1 (Azul), 1 = P2 (Rojo), 2 = P3 (Azul), 3 = P4 (Rojo)

            public string ConnectionId { get; set; } = string.Empty;

            public string UserId { get; set; } = string.Empty;

            public string Name { get; set; } = string.Empty;

            public string AvatarUrl { get; set; } = string.Empty;

            public int Team { get; set; } // 1 or 2

            public string Role { get; set; } = string.Empty;

            public bool IsReady { get; set; } = true;

            public bool IsConnected { get; set; } = true;

            public DateTime? DisconnectedAt { get; set; }
            public bool HasRecordedMatch { get; set; } = false;

        }



        public class PlayedCard2v2Dto

        {

            public int SeatIndex { get; set; }

            public int CardId { get; set; }

        }



        public class Room2v2Session

        {

            public string RoomName { get; set; } = string.Empty;

            public bool IsFriendlyRoom { get; set; } = false;

            public int Bet { get; set; } = 200;

            public int GameId { get; set; } = 0;

            public List<Seat2v2> Seats { get; set; } = new List<Seat2v2>();

            public bool GameStarted { get; set; } = false;

            public bool IsStarting { get; set; } = false;

            public bool HasPaidOut { get; set; } = false;

            public DateTime LastHandDealtAt { get; set; } = DateTime.MinValue;

            public string CurrentInitHand { get; set; } = string.Empty;

            public int PointsTeam1 { get; set; } = 0;

            public int PointsTeam2 { get; set; } = 0;

            public int TricksTeam1 { get; set; } = 0;

            public int TricksTeam2 { get; set; } = 0;

            public int CurrentStake { get; set; } = 1;

            public int PendingStake { get; set; } = 0;

            public int StakeAskerSeat { get; set; } = -1;

            public int StakeAskerTeam { get; set; } = 0;

            public int LastStakeTeam { get; set; } = 0;

            public int CurrentTurn { get; set; } = 0;

            public int LeadPlayer { get; set; } = 0;

            public List<PlayedCard2v2Dto> CurrentTrick { get; set; } = new List<PlayedCard2v2Dto>();

            public List<PlayedCard2v2Dto> HandHistoryCards { get; set; } = new List<PlayedCard2v2Dto>();

            public int HandCount { get; set; } = 0;

            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

            public DateTime LastTurnStartedAt { get; set; } = DateTime.UtcNow;



            // Tumba y Tumba de para atrás oficial 2 vs 2

            public bool IsTumbaTeam1 { get; set; } = false;

            public bool IsTumbaTeam2 { get; set; } = false;

            public bool IsTumbaDeParaAtrasTeam1 { get; set; } = false;

            public bool IsTumbaDeParaAtrasTeam2 { get; set; } = false;

            public bool IsTumbaDecisionPending { get; set; } = false;

            public bool IsHandResolving { get; set; } = false;

            public int LastHandStarter { get; set; } = 0;

            public bool IsGameOver { get; set; } = false;

            public int WinningTeam { get; set; } = 0;



            public void UpdateTumbaStatus(int oldT1 = -1, int oldT2 = -1)

            {

                if (oldT1 != -1)

                {

                    if (oldT1 >= 9 && PointsTeam1 == 8) IsTumbaDeParaAtrasTeam1 = true;

                    else if (PointsTeam1 != 8) IsTumbaDeParaAtrasTeam1 = false;

                }

                IsTumbaTeam1 = PointsTeam1 >= 9 || (IsTumbaDeParaAtrasTeam1 && PointsTeam1 == 8);



                if (oldT2 != -1)

                {

                    if (oldT2 >= 9 && PointsTeam2 == 8) IsTumbaDeParaAtrasTeam2 = true;

                    else if (PointsTeam2 != 8) IsTumbaDeParaAtrasTeam2 = false;

                }

                IsTumbaTeam2 = PointsTeam2 >= 9 || (IsTumbaDeParaAtrasTeam2 && PointsTeam2 == 8);

            }

        }



        private static Dictionary<string, Room2v2Session> rooms2v2 = new Dictionary<string, Room2v2Session>();

        private static readonly object rooms2v2Lock = new object();



        public class Room1v1Session

        {

            public string RoomName { get; set; } = string.Empty;

            public int Bet { get; set; } = 200;

            public List<Seat2v2> Seats { get; set; } = new List<Seat2v2>();

            public bool GameStarted { get; set; } = false;

            public int GameId { get; set; } = 0;

            public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        }



        private static Dictionary<string, Room1v1Session> rooms1v1 = new Dictionary<string, Room1v1Session>();

        private static readonly object rooms1v1Lock = new object();



        private static Dictionary<string, GamePlayOneVsOne> solitaireSessions = new Dictionary<string, GamePlayOneVsOne>();

        private static readonly object solitaireLock = new object();



        private static List<MatchQueueItem> matchmakingQueue = new List<MatchQueueItem>();

        private static readonly object queueLock = new object();



        private static Dictionary<int, DateTime> _lastHandChangeTime1vs1 = new Dictionary<int, DateTime>();

        private static readonly object _handChangeLock1vs1 = new object();



        private GameOrder sentence = new GameOrder();



        private static int counter = 0;



        public override async Task OnConnectedAsync()

        {

            var id = Context.ConnectionId;

            counter++;

            GamePlayer q = new GamePlayer(id.ToString(), "Jugador-" + counter.ToString(), "buzon@correo.com");

            lock (users)

            {

                users.Add(q);

            }

            Console.WriteLine($"Cliente: {q} y Cantidad de elementos en Users: {users.Count}");

            await base.OnConnectedAsync();

        }



        public Task<string> Ping()

        {

            return Task.FromResult("pong");

        }

        public async Task RegisterAdminAlertChannel(string? adminToken)
        {
            if (PericonAPI.Classes.AdminSecurity.ValidateToken(adminToken))
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, "Admins");
            }
        }

        public static bool TryConsumeAuthorizedMatchRecord(
            int userId,
            string? username,
            ref bool won,
            ref int verifiedBet,
            out bool is2v2Match)
        {
            is2v2Match = false;
            string cleanUser = (username ?? "").Trim();

            lock (rooms2v2Lock)
            {
                foreach (var kvp in rooms2v2)
                {
                    var s = kvp.Value;
                    if (!s.GameStarted && !s.IsGameOver && s.PointsTeam1 < 10 && s.PointsTeam2 < 10)
                        continue;

                    var seat = s.Seats.FirstOrDefault(st =>
                        !st.HasRecordedMatch &&
                        ((userId > 0 && st.UserId == userId.ToString()) ||
                         (!string.IsNullOrEmpty(cleanUser) && string.Equals(st.Name, cleanUser, StringComparison.OrdinalIgnoreCase))));

                    if (seat != null && (s.IsGameOver || s.PointsTeam1 >= 10 || s.PointsTeam2 >= 10))
                    {
                        seat.HasRecordedMatch = true;
                        bool teamWon = (seat.Team == 1 && s.PointsTeam1 >= 10)
                                    || (seat.Team == 2 && s.PointsTeam2 >= 10)
                                    || (s.WinningTeam > 0 && s.WinningTeam == seat.Team);
                        won = teamWon;
                        verifiedBet = s.IsFriendlyRoom ? 10 : Math.Clamp(s.Bet > 0 ? s.Bet : verifiedBet, 10, 5000);
                        is2v2Match = true;
                        return true;
                    }
                }
            }

            int? consumedSolitaireGameId = null;
            bool foundInGames = false;
            int foundBet = verifiedBet;
            bool foundWon = won;

            lock (games)
            {
                for (int i = games.Count - 1; i >= 0; i--)
                {
                    var g = games[i];
                    if (g == null || g.HasPaidOut) continue;

                    bool matchesUser = (userId > 0 && g.UserIdPOne == userId.ToString())
                                    || (!string.IsNullOrEmpty(cleanUser) && string.Equals(g.NamePOne, cleanUser, StringComparison.OrdinalIgnoreCase));

                    if (matchesUser && (g.PointsOne >= 9 || g.PointsTwo >= 9 || g.IsTumbaOne || g.IsTumbaTwo || g.IsFinished))
                    {
                        g.HasPaidOut = true;
                        g.IsFinished = true;
                        g.IsActive = false;
                        if (g.IsSolitaire)
                        {
                            foundWon = ValidateSolitaireOutcome(g, won);
                            consumedSolitaireGameId = g.Id;
                        }
                        else if (g.PointsOne >= 9 || g.PointsTwo >= 9)
                        {
                            foundWon = g.PointsOne >= 9 && g.PointsOne > g.PointsTwo;
                        }
                        foundBet = Math.Clamp(g.Coins > 0 ? g.Coins : verifiedBet, 10, 5000);
                        foundInGames = true;
                        break;
                    }
                }
            }

            if (foundInGames)
            {
                if (consumedSolitaireGameId.HasValue)
                {
                    int sid = consumedSolitaireGameId.Value;
                    lock (solitaireLock)
                    {
                        var keysToRemove = solitaireSessions.Where(kv => kv.Value?.Id == sid).Select(kv => kv.Key).ToList();
                        foreach (var k in keysToRemove) solitaireSessions.Remove(k);
                    }
                }
                won = foundWon;
                verifiedBet = foundBet;
                is2v2Match = false;
                return true;
            }

            // Respaldo directo en solitaireSessions por si la sesión aún no fue reflejada en games (misma validación de resultado)
            lock (solitaireLock)
            {
                var solEntry = solitaireSessions.FirstOrDefault(kv =>
                    kv.Value != null && !kv.Value.HasPaidOut &&
                    ((userId > 0 && kv.Value.UserIdPOne == userId.ToString()) ||
                     (!string.IsNullOrEmpty(cleanUser) && string.Equals(kv.Value.NamePOne, cleanUser, StringComparison.OrdinalIgnoreCase))) &&
                    (kv.Value.PointsOne >= 9 || kv.Value.PointsTwo >= 9 || kv.Value.IsTumbaOne || kv.Value.IsTumbaTwo || kv.Value.IsFinished));

                if (solEntry.Value != null)
                {
                    var s = solEntry.Value;
                    s.HasPaidOut = true;
                    s.IsFinished = true;
                    s.IsActive = false;
                    solitaireSessions.Remove(solEntry.Key);
                    won = ValidateSolitaireOutcome(s, won);
                    verifiedBet = Math.Clamp(s.Coins > 0 ? s.Coins : verifiedBet, 10, 5000);
                    is2v2Match = false;
                    return true;
                }
            }

            return false;
        }

        private static bool ValidateSolitaireOutcome(GamePlayOneVsOne s, bool clientWon)
        {
            if (s.IsTumbaOne && s.IsTumbaTwo) return clientWon; // Obligado: cualquiera de los dos pudo ganar
            if (s.IsTumbaOne && !s.IsTumbaTwo && s.PointsTwo < 9) return clientWon;
            if (s.IsTumbaTwo && !s.IsTumbaOne && s.PointsOne < 9) return false;
            if (s.PointsOne >= 9 || s.PointsTwo >= 9) return s.PointsOne >= 9 && s.PointsOne > s.PointsTwo;
            return clientWon;
        }



        public static object? GetLiveTournamentMatchSnapshot(int gameId)
        {
            if (gameId <= 0) return null;
            lock (games)
            {
                var g = games.FirstOrDefault(x => x.Id == gameId);
                if (g == null) return null;

                int leadCardId = -1;
                if (g.CurrentLeadMove != null && !string.IsNullOrWhiteSpace(g.CurrentLeadMove.content))
                {
                    var parts = g.CurrentLeadMove.content.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length > 2 && int.TryParse(parts[2], out int parsed))
                    {
                        leadCardId = parsed;
                    }
                }

                bool isObligado = (g.IsTumbaOne || g.PointsOne >= 9) && (g.IsTumbaTwo || g.PointsTwo >= 9);
                string winnerName = "";
                if (g.IsFinished)
                {
                    if (g.PointsOne > g.PointsTwo) winnerName = g.NamePOne;
                    else if (g.PointsTwo > g.PointsOne) winnerName = g.NamePTwo;
                }

                return new
                {
                    isLive = g.IsActive && !g.IsFinished,
                    gameId = g.Id,
                    playerOneName = g.NamePOne,
                    playerTwoName = g.NamePTwo,
                    pointsOne = g.PointsOne,
                    pointsTwo = g.PointsTwo,
                    roundOne = g.RoundOne,
                    roundTwo = g.RoundTwo,
                    handCount = g.HandCount,
                    currentStake = g.CurrentStake > 0 ? g.CurrentStake : 1,
                    lifeCardId = g.Life?.Id ?? -1,
                    leadCardId = leadCardId,
                    leadPlayer = g.LeadPlayer,
                    isPlayerOneTurn = g.PlayerTurn,
                    isTumbaOne = g.IsTumbaOne,
                    isTumbaTwo = g.IsTumbaTwo,
                    isObligado = isObligado,
                    cardsOneCount = g.CardsOne?.Count ?? 0,
                    cardsTwoCount = g.CardsTwo?.Count ?? 0,
                    isFinished = g.IsFinished,
                    winnerName = winnerName,
                    isBotMatch = g.IsBotMatch,
                    lastTurnActionAtUtc = g.LastTurnActionAt.ToString("o")
                };
            }
        }

        public static object GetLiveActivityStatus()

        {

            int sol = 0;

            lock (solitaireLock)

            {

                lock (users)

                {

                    sol = solitaireSessions.Values.Count(g => g.IsActive && !g.IsFinished && users.Any(u => u.Id == g.IdPOne));

                }

            }

            int pvp1v1 = 0;

            lock (games)

            {

                lock (users)

                {

                    pvp1v1 = games.Count(g => !g.IsSolitaire && g.IsActive && 

                        users.Any(u => u.Id == g.IdPOne) && 

                        users.Any(u => u.Id == g.IdPTwo));

                }

            }

            int pvp2v2 = 0;

            lock (games2vs2) { pvp2v2 = games2vs2.Count(g => g.IsActive); }

            int queue = 0;

            lock (queueLock) { queue = matchmakingQueue.Count; }

            int online = 0;

            lock (users)

            {

                // Contar usuarios reales únicos identificados por nombre/correo,

                // más visitantes anónimos únicos con conexión activa en este instante.

                var identifiedUsers = users

                    .Where(u => !string.IsNullOrEmpty(u.Name) && !u.Name.StartsWith("Jugador-"))

                    .Select(u => u.Name.ToLowerInvariant())

                    .Distinct()

                    .Count();



                var anonymousSockets = users

                    .Count(u => string.IsNullOrEmpty(u.Name) || u.Name.StartsWith("Jugador-"));



                online = identifiedUsers + anonymousSockets;

            }



            return new

            {

                onlineUsers = online,

                activeSolitaire = sol,

                active1v1 = pvp1v1,

                active2v2 = pvp2v2,

                inQueue = queue,

                totalActiveGames = sol + pvp1v1 + pvp2v2

            };

        }



        // 

        public static GamePlayer SearchPlayer(string id)

        {

            lock (users)

            {

                return users.FirstOrDefault(player => player.Id.Equals(id)) ?? new GamePlayer();

            }

        }



        public async Task SetPlayer()

        {

            Console.WriteLine($"SetPlayer. Cliente: {Context.ConnectionId}");

            GamePlayer user = new GamePlayer { Name = "nulo" };

            lock (users)

            {

                var found = users.FirstOrDefault(x => x.Id.Equals(Context.ConnectionId));

                if (found != null)

                {

                    Console.WriteLine("Está en la lista!");

                    user = found;

                }

            }

            await Clients.Client(user.Id ?? Context.ConnectionId).SendAsync("GetPlayer", user);

        }



        public async Task IdentifyPlayer(string playerName, string email, int coins)

        {

            Console.WriteLine($"IdentifyPlayer. Cliente: {Context.ConnectionId}, Nombre: {playerName}");

            int realCoins = coins;

            try

            {

                using (var scope = _scopeFactory.CreateScope())

                {

                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                    var dbUser = db.Users.FirstOrDefault(u =>

                        (!string.IsNullOrEmpty(playerName) && u.Username.ToLower() == playerName.ToLower()) ||

                        (!string.IsNullOrEmpty(email) && u.Email.ToLower() == email.ToLower()));

                    if (dbUser != null)

                    {

                        realCoins = dbUser.Coins;

                    }

                }

            }

            catch (Exception ex)

            {

                Console.WriteLine($"[IdentifyPlayer DB check error] {ex.Message}");

            }



            GamePlayer? toNotify = null;

            lock (users)

            {

                if (!string.IsNullOrWhiteSpace(playerName))

                {

                    users.RemoveAll(u => u.Id != Context.ConnectionId && 

                                        !string.IsNullOrEmpty(u.Name) && 

                                        u.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase));

                }



                foreach (var user in users)

                {

                    if (user.Id.Equals(Context.ConnectionId))

                    {

                        if (!string.IsNullOrWhiteSpace(playerName)) user.Name = playerName;

                        if (!string.IsNullOrWhiteSpace(email)) user.Email = email;

                        user.Coins = Math.Max(0, realCoins);

                        toNotify = user;

                        break;

                    }

                }



                if (toNotify == null)

                {

                    toNotify = new GamePlayer(Context.ConnectionId, playerName ?? "Jugador", email ?? "")

                    {

                        Coins = Math.Max(0, realCoins),

                        Active = true

                    };

                    users.Add(toNotify);

                }

            }



            if (toNotify != null)

            {

                await Clients.Client(toNotify.Id).SendAsync("GetPlayer", toNotify);

            }

        }



        public async Task GetListPlayers()

        {

            Console.WriteLine($"GetListPlayers. Cliente: {Context.ConnectionId}");

            List<Player> listuser = new List<Player>();

            lock (users)

            {

                foreach (GamePlayer x in users)

                {

                    if (x.Id.Equals(Context.ConnectionId) == false)

                    {

                        Player w = new Player(x.Name, x.Id);

                        listuser.Add(w);

                    }

                }

            }

            await Clients.Client(Context.ConnectionId).SendAsync("RetListPlayers", listuser);

        }



        public async Task AskInvitePlayer(GameMessage move)

        {

            Console.WriteLine($"AskInvitePlayer. Cliente: {Context.ConnectionId}, Orden: {move}");

            GamePlayer dataplay = SearchPlayer(Context.ConnectionId);

            await Clients.Client(move.content).SendAsync("InvitedGame", dataplay);

        }



        public async Task Ask369Game(GameMessage move)

        {

            Console.WriteLine($"Ask369Game. Cliente: {Context.ConnectionId}, Orden: {move}");

            GamePlayer dataplay = SearchPlayer(Context.ConnectionId);

            int numg = FindGame1vs1(move.game);

            if (numg < 0 || numg >= games.Count || games[numg].HasPaidOut || games[numg].IsFinished || !games[numg].IsActive)

            {

                await Clients.Caller.SendAsync("GameAlreadyFinished", new

                {

                    gameId = move.game,

                    message = "La partida ya ha concluido y fue liquidada.",

                    redirectTo = "/desk"

                });

                return;

            }



            // Si la mano ya está definida o en transición al siguiente reparto, bloquear Pedir

            if (games[numg].IsHandTransitioning || games[numg].RoundOne >= 2 || games[numg].RoundTwo >= 2 ||

                (games[numg].RoundOne == 0 && games[numg].RoundTwo == 0 && games[numg].CardsOne.Count == 0))

            {

                Console.WriteLine($"[Ask369Game] Pedir bloqueado: mano ya resuelta o en transición (IsHandTransitioning={games[numg].IsHandTransitioning}, R1={games[numg].RoundOne}, R2={games[numg].RoundTwo}).");

                await SyncTable1vs1(move.game);

                return;

            }



            // En Tumba no está permitido pedir

            if (games[numg].IsTumbaOne || games[numg].IsTumbaTwo || games[numg].PointsOne >= 9 || games[numg].PointsTwo >= 9 ||

                (games[numg].IsTumbaDeParaAtrasOne && games[numg].PointsOne == 8) || (games[numg].IsTumbaDeParaAtrasTwo && games[numg].PointsTwo == 8))

            {

                Console.WriteLine("[Ask369Game] Pedir bloqueado porque un jugador está en Tumba.");

                await SyncTable1vs1(move.game);

                return;

            }



            bool callerIsP1 = (Context.ConnectionId == games[numg].IdPOne);

            int callerNum = callerIsP1 ? 1 : 2;



            if (games[numg].LastStakeAsker == callerNum)

            {

                Console.WriteLine($"[Ask369Game] Pedir bloqueado: el jugador {callerNum} ya pidió previamente sin revire.");

                await SyncTable1vs1(move.game);

                return;

            }

            games[numg].LastStakeAsker = callerNum;

            string sentto = callerIsP1 ? games[numg].IdPTwo : games[numg].IdPOne;



            GameMessage data = new GameMessage();

            switch (move.order)

            {

                case 70:    // 70 .. 72 POne, 73 .. 75 PTwo

                case 73:

                    games[numg].Ask369 = 1;

                    data.content = "1";

                    break;

                case 71:

                case 74:

                    games[numg].Ask369 = 4;

                    data.content = "4";

                    break;

                case 72:

                case 75:

                    games[numg].Ask369 = 7;

                    data.content = "7";

                    break;

            }

            data.game = move.game;

            data.order = 76;

            games[numg].PendingAsk369Message = data;

            if (!string.IsNullOrEmpty(sentto))

            {

                await Clients.Client(sentto).SendAsync("Asked369Game", data);

            }

            await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Asked369Game", data);



            if (games[numg].IsBotMatch && callerIsP1)

            {

                _ = Task.Run(async () =>

                {

                    await Task.Delay(Random.Shared.Next(1800, 2900));

                    await ExecuteBotAnswerStake1vs1(move.game, move.order);

                });

            }

        }



        public async Task Answer369Game(GameMessage move)

        {

            Console.WriteLine($"Answer369Game. Cliente: {Context.ConnectionId}, Orden: {move}");

            int numg = FindGame1vs1(move.game);

            if (numg < 0 || numg >= games.Count || games[numg].HasPaidOut || games[numg].IsFinished || !games[numg].IsActive)

            {

                await Clients.Caller.SendAsync("GameAlreadyFinished", new

                {

                    gameId = move.game,

                    message = "La partida ya ha concluido y fue liquidada.",

                    redirectTo = "/desk"

                });

                return;

            }



            string[] daticos = move.content.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            if (daticos.Length < 2)

            {

                await SyncTable1vs1(move.game);

                return;

            }

            int chosen = int.Parse(daticos[daticos.Length - 1]);



            bool callerIsP1 = (Context.ConnectionId == games[numg].IdPOne);

            if (callerIsP1) games[numg].P1DisconnectedAt = null;

            else games[numg].P2DisconnectedAt = null;

            games[numg].LastTurnActionAt = DateTime.UtcNow;



            string ownto = Context.ConnectionId;

            string sentto = callerIsP1 ? games[numg].IdPTwo : games[numg].IdPOne;



            GameMessage data = new GameMessage();

            data.game = move.game;

            data.order = 77;



            int oldP1 = games[numg].PointsOne;

            int oldP2 = games[numg].PointsTwo;



            switch (chosen)

            {

                case 2: // Acepta 3

                    games[numg].CurrentStake = 3;

                    games[numg].Ask369 = 3;

                    games[numg].LastStakeAsker = callerIsP1 ? 2 : 1;

                    games[numg].PendingAsk369Message = null;

                    data.content = $"2 {games[numg].PointsOne} {games[numg].PointsTwo}";

                    await Clients.Client(ownto).SendAsync("EndAsk369Round", data);

                    if (!string.IsNullOrEmpty(sentto)) await Clients.Client(sentto).SendAsync("Answered369Game", data);

                    await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Answered369Game", data);



                    if (games[numg].IsBotMatch && callerIsP1)

                    {

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(Random.Shared.Next(1200, 2000));

                            await ExecuteBotMove1vs1(move.game);

                        });

                    }

                    break;

                case 3: // Rechaza 3 -> Quien pidió 3 (rival de caller) gana 1 punto

                    games[numg].Ask369 = -1;

                    games[numg].LastStakeAsker = 0;

                    games[numg].RoundOne = 0;

                    games[numg].RoundTwo = 0;

                    games[numg].PendingAsk369Message = null;

                    games[numg].IsHandTransitioning = true;

                    games[numg].CurrentLeadMove = null;

                    games[numg].LeadPlayer = 0;

                    games[numg].CardsOne.Clear();

                    games[numg].CardsTwo.Clear();

                    if (callerIsP1) games[numg].PointsTwo += 1;

                    else games[numg].PointsOne += 1;

                    games[numg].UpdateTumbaStatus(oldP1, oldP2);

                    data.content = $"3 {games[numg].PointsOne} {games[numg].PointsTwo}";

                    await Clients.Client(ownto).SendAsync("EndAsk369Round", data);

                    if (!string.IsNullOrEmpty(sentto)) await Clients.Client(sentto).SendAsync("Answered369Game", data);

                    await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Answered369Game", data);



                    if (games[numg].IsBotMatch && callerIsP1)

                    {

                        _ = TriggerBotTaunt(games[numg], "miedo", "¡Te dio culillo!", "🐔", 400);

                    }



                    {

                        int gId = move.game;

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(2500);

                            int idx = FindGame1vs1(gId);

                            if (idx >= 0 && idx < games.Count && !games[idx].IsFinished && games[idx].IsActive)

                            {

                                await ChangeGame1vs1Core(gId);

                            }

                        });

                    }

                    break;

                case 4: // Revira a 6 (propone 6 a sentto)

                    games[numg].LastStakeAsker = callerIsP1 ? 1 : 2;

                    data.order = 76;

                    data.content = "4";

                    data.game = move.game;

                    games[numg].PendingAsk369Message = data;

                    if (!string.IsNullOrEmpty(sentto)) await Clients.Client(sentto).SendAsync("Asked369Game", data);

                    await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Asked369Game", data);



                    if (games[numg].IsBotMatch && callerIsP1)

                    {

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(Random.Shared.Next(1800, 2800));

                            await ExecuteBotAnswerStake1vs1(move.game, 74);

                        });

                    }

                    break;

                case 5: // Acepta 6

                    games[numg].CurrentStake = 6;

                    games[numg].Ask369 = 6;

                    games[numg].LastStakeAsker = callerIsP1 ? 2 : 1;

                    games[numg].PendingAsk369Message = null;

                    data.content = $"5 {games[numg].PointsOne} {games[numg].PointsTwo}";

                    await Clients.Client(ownto).SendAsync("EndAsk369Round", data);

                    if (!string.IsNullOrEmpty(sentto)) await Clients.Client(sentto).SendAsync("Answered369Game", data);

                    await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Answered369Game", data);



                    if (games[numg].IsBotMatch && callerIsP1)

                    {

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(Random.Shared.Next(1200, 2000));

                            await ExecuteBotMove1vs1(move.game);

                        });

                    }

                    break;

                case 6: // Rechaza 6 -> Quien propuso 6 gana las 3 piedras ya pactadas

                    games[numg].Ask369 = -1;

                    games[numg].LastStakeAsker = 0;

                    games[numg].RoundOne = 0;

                    games[numg].RoundTwo = 0;

                    games[numg].PendingAsk369Message = null;

                    games[numg].IsHandTransitioning = true;

                    games[numg].CurrentLeadMove = null;

                    games[numg].LeadPlayer = 0;

                    games[numg].CardsOne.Clear();

                    games[numg].CardsTwo.Clear();

                    if (callerIsP1) games[numg].PointsTwo += 3;

                    else games[numg].PointsOne += 3;

                    games[numg].UpdateTumbaStatus(oldP1, oldP2);

                    data.content = $"6 {games[numg].PointsOne} {games[numg].PointsTwo}";

                    await Clients.Client(ownto).SendAsync("EndAsk369Round", data);

                    if (!string.IsNullOrEmpty(sentto)) await Clients.Client(sentto).SendAsync("Answered369Game", data);

                    await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Answered369Game", data);



                    {

                        int gId = move.game;

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(2500);

                            int idx = FindGame1vs1(gId);

                            if (idx >= 0 && idx < games.Count && !games[idx].IsFinished && games[idx].IsActive)

                            {

                                await ChangeGame1vs1Core(gId);

                            }

                        });

                    }

                    break;

                case 7: // Revira a 9 (propone 9 a sentto)

                    games[numg].LastStakeAsker = callerIsP1 ? 1 : 2;

                    data.order = 76;

                    data.content = "7";

                    data.game = move.game;

                    games[numg].PendingAsk369Message = data;

                    if (!string.IsNullOrEmpty(sentto)) await Clients.Client(sentto).SendAsync("Asked369Game", data);

                    await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Asked369Game", data);



                    if (games[numg].IsBotMatch && callerIsP1)

                    {

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(Random.Shared.Next(1800, 2800));

                            await ExecuteBotAnswerStake1vs1(move.game, 75);

                        });

                    }

                    break;

                case 8: // Acepta 9

                    games[numg].CurrentStake = 9;

                    games[numg].Ask369 = 9;

                    games[numg].LastStakeAsker = callerIsP1 ? 2 : 1;

                    games[numg].PendingAsk369Message = null;

                    data.content = $"8 {games[numg].PointsOne} {games[numg].PointsTwo}";

                    await Clients.Client(ownto).SendAsync("EndAsk369Round", data);

                    if (!string.IsNullOrEmpty(sentto)) await Clients.Client(sentto).SendAsync("Answered369Game", data);

                    await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Answered369Game", data);



                    if (games[numg].IsBotMatch && callerIsP1)

                    {

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(Random.Shared.Next(1200, 2000));

                            await ExecuteBotMove1vs1(move.game);

                        });

                    }

                    break;

                case 9: // Rechaza 9 -> Quien propuso 9 gana las 6 piedras ya pactadas

                    games[numg].Ask369 = -1;

                    games[numg].LastStakeAsker = 0;

                    games[numg].RoundOne = 0;

                    games[numg].RoundTwo = 0;

                    games[numg].PendingAsk369Message = null;

                    games[numg].IsHandTransitioning = true;

                    games[numg].CurrentLeadMove = null;

                    games[numg].LeadPlayer = 0;

                    games[numg].CardsOne.Clear();

                    games[numg].CardsTwo.Clear();

                    if (callerIsP1) games[numg].PointsTwo += 6;

                    else games[numg].PointsOne += 6;

                    games[numg].UpdateTumbaStatus(oldP1, oldP2);

                    data.content = $"9 {games[numg].PointsOne} {games[numg].PointsTwo}";

                    await Clients.Client(ownto).SendAsync("EndAsk369Round", data);

                    if (!string.IsNullOrEmpty(sentto)) await Clients.Client(sentto).SendAsync("Answered369Game", data);

                    await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("Answered369Game", data);



                    {

                        int gId = move.game;

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(2500);

                            int idx = FindGame1vs1(gId);

                            if (idx >= 0 && idx < games.Count && !games[idx].IsFinished && games[idx].IsActive)

                            {

                                await ChangeGame1vs1Core(gId);

                            }

                        });

                    }

                    break;

            }

        }



        public async Task AnswerInvitePlayer(GameMessage move)

        {

            Console.WriteLine($"AnswerInvitePlayer. Cliente: {Context.ConnectionId}, Orden: {move}");

            GamePlayer dataplay = SearchPlayer(Context.ConnectionId);

            GameMessage data = new GameMessage();

            if (move.order == 95)

            {

                data.content = dataplay.Id;

                data.game = 0;

                data.order = 97;

                await Clients.Client(move.content).SendAsync("InviteGame", data);

            } else

            {

                data.content = dataplay.Id;

                data.game = 0;

                data.order = 98;

                await Clients.Client(move.content).SendAsync("InviteGame", data);

            }

        }



        public async Task SendQuickPhrase(string roomName, string playerName, string phrase, int seatIndex)

        {

            if (string.IsNullOrWhiteSpace(roomName) || string.IsNullOrWhiteSpace(phrase)) return;

            Console.WriteLine($"[SendQuickPhrase] Sala: {roomName}, Jugador: {playerName}, Frase: {phrase}");

            await Clients.Group(roomName).SendAsync("ReceiveQuickPhrase", new

            {

                playerName,

                phrase,

                seatIndex,

                senderConnectionId = Context.ConnectionId

            });

        }



        // ==========================================

        // SISTEMA DE MOFA CRIOLLA Y REACCIONES (BOTS Y JUGADORES)

        // ==========================================

        private static readonly Dictionary<int, DateTime> _botLastTauntTime = new Dictionary<int, DateTime>();



        public static async Task TriggerBotTaunt(GamePlayOneVsOne g, string key, string text, string emoji, int delayMs = 600)

        {

            if (_staticHubContext == null || g == null || !g.IsBotMatch || !g.IsActive || g.HasPaidOut) return;



            lock (_botLastTauntTime)

            {

                if (_botLastTauntTime.TryGetValue(g.Id, out DateTime lastTime))

                {

                    if ((DateTime.UtcNow - lastTime).TotalSeconds < 6) return;

                }

                _botLastTauntTime[g.Id] = DateTime.UtcNow;

            }



            _ = Task.Run(async () =>

            {

                try

                {

                    if (delayMs > 0) await Task.Delay(delayMs);

                    if (!g.IsActive || g.HasPaidOut) return;



                    string botName = !string.IsNullOrWhiteSpace(g.NamePTwo) ? g.NamePTwo : "Cheo";

                    var payload = new

                    {

                        gameId = g.Id,

                        reactionKey = key,

                        reactionText = text,

                        emoji = emoji,

                        senderId = "bot",

                        senderName = botName,

                        isPlayerOne = false,

                        isBot = true

                    };



                    Console.WriteLine($"[BotTaunt] Bot '{botName}' en juego {g.Id}: {text} ({key})");

                    if (!string.IsNullOrEmpty(g.IdPOne))

                    {

                        await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("ReceiveGameReaction", payload);

                    }

                    await _staticHubContext.Clients.Group($"game1vs1_{g.Id}").SendAsync("ReceiveGameReaction", payload);

                }

                catch (Exception ex)

                {

                    Console.WriteLine($"[TriggerBotTaunt Exception] {ex.Message}");

                }

            });

        }



        public async Task SendGameReaction(int gameId, string reactionKey, string reactionText, string emoji)

        {

            if (gameId <= 0 || string.IsNullOrWhiteSpace(reactionKey)) return;

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count) return;

            var g = games[numg];



            string callerId = Context.ConnectionId;

            string senderName = SearchPlayer(callerId)?.Name ?? "Jugador";

            bool isP1 = (callerId == g.IdPOne);



            var payload = new

            {

                gameId,

                reactionKey,

                reactionText,

                emoji,

                senderId = callerId,

                senderName,

                isPlayerOne = isP1,

                isBot = false

            };



            Console.WriteLine($"[SendGameReaction] Game: {gameId}, De: {senderName}, Clave: {reactionKey}");

            await Clients.Group($"game1vs1_{gameId}").SendAsync("ReceiveGameReaction", payload);

            if (!string.IsNullOrEmpty(g.IdPOne) && g.IdPOne != callerId)

            {

                await Clients.Client(g.IdPOne).SendAsync("ReceiveGameReaction", payload);

            }

            if (!string.IsNullOrEmpty(g.IdPTwo) && g.IdPTwo != callerId)

            {

                await Clients.Client(g.IdPTwo).SendAsync("ReceiveGameReaction", payload);

            }



            // Si el rival es un bot, el bot responde de forma contextual con 40% de probabilidad

            if (g.IsBotMatch && isP1)

            {

                _ = Task.Run(async () =>

                {

                    await Task.Delay(Random.Shared.Next(1600, 2600));

                    if (!g.IsActive || g.HasPaidOut) return;

                    if (Random.Shared.NextDouble() < 0.40)

                    {

                        switch (reactionKey)

                        {

                            case "pide_guapo":

                                await TriggerBotTaunt(g, "te_acepto", "¡Voy con todo!", "⚡", 0);

                                break;

                            case "te_tumbe":

                                await TriggerBotTaunt(g, "espera", "¡Tranquilo que el juego no se acaba!", "😉", 0);

                                break;

                            case "mantequilla":

                                await TriggerBotTaunt(g, "espera", "¡No cantes victoria todavía!", "😈", 0);

                                break;

                            case "perrera":

                                await TriggerBotTaunt(g, "revancha", "¡Pide revancha a ver si es verdad!", "⚔️", 0);

                                break;

                        }

                    }

                });

            }

        }



        // Métodos de desarrollo de los juegos a modo 1 vs 1



        public static GamePlayer GetPlayerData(string _id)

        {

            lock (users)

            {

                return users.FirstOrDefault(w => w.Id == _id) ?? new GamePlayer();

            }

        }



        // Se define el juego



        public async Task SetGame1vs1(GameMessage move) // order = 90

        {

            Console.WriteLine($"SetGame1vs1. Cliente: {Context.ConnectionId}, Orden: {move}");

            string POne = Context.ConnectionId;

            string PTwo = move.content;

            GamePlayOneVsOne newgame = new GamePlayOneVsOne(POne, PTwo);

            GamePlayer QOne = GetPlayerData(POne);

            GamePlayer QTwo = GetPlayerData(PTwo);

            string name1 = !string.IsNullOrEmpty(QOne.Name) && !QOne.Name.StartsWith("Jugador-") ? QOne.Name : (QOne.Name ?? "Jugador 1");

            string name2 = !string.IsNullOrEmpty(QTwo.Name) && !QTwo.Name.StartsWith("Jugador-") ? QTwo.Name : (QTwo.Name ?? "Jugador 2");

            newgame.NamePOne = name1;

            newgame.NamePTwo = name2;

            newgame.EmailPOne = QOne.Email ?? "";

            newgame.EmailPTwo = QTwo.Email ?? "";

            newgame.RoomName = $"match-{newgame.Id}";

            newgame.IsFriendlyRoom = false;



            // Sorteo de mano inicial 50% / 50%

            Random rng = new Random();

            int startingPlayer = rng.Next(2) == 0 ? 1 : 2;

            newgame.HandStarter = startingPlayer;

            newgame.PlayerTurn = (startingPlayer == 1);

            newgame.HandCount = 1;

            newgame.LastTurnActionAt = DateTime.UtcNow;

            newgame.P1DisconnectedAt = null;

            newgame.P2DisconnectedAt = null;



            newgame.Deck.RandomCards();

            newgame.Id = newgame.GenerateSeed(games);

            newgame.ShuffleCards_1vs1();

            games.Add(newgame);

            GameMessage sentence = new GameMessage();

            sentence.game = newgame.Id;

            sentence.order = 99;

            string previewcontent = $"{POne}|{name1}|{PTwo}|{name2}|";

            sentence.content = previewcontent + "1";

            Console.WriteLine($"Juego creado: {newgame.Id}, Mano inicial: {newgame.InitHand}, Inicia P{startingPlayer}");

            await Clients.Client(POne).SendAsync("ReadyToGame1vs1", sentence);

            sentence.content = previewcontent + "0";

            await Clients.Client(PTwo).SendAsync("ReadyToGame1vs1", sentence);

        }





        public Task LogClientEvent(GameMessage move)

        {

            GameLogger.Log(move.game, $"ClientReport:{Context.ConnectionId}", $"Order:{move.order} - {move.content}");

            return Task.CompletedTask;

        }



        public async Task ChangeGame1vs1(GameMessage move) // order = 90

        {

            GameLogger.Log(move.game, "ChangeGame1vs1", $"Cliente: {Context.ConnectionId}, Orden: {move.order}");

            await ChangeGame1vs1Core(move.game, Context.ConnectionId);

        }



        public static async Task ChangeGame1vs1Core(int gameId, string? callerConnectionId = null)

        {

            if (_staticHubContext == null) return;

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count)

            {

                GameLogger.Log(gameId, "ChangeGame1vs1", $"WARNING: Juego {gameId} no encontrado.");

                if (!string.IsNullOrEmpty(callerConnectionId))

                {

                    await _staticHubContext.Clients.Client(callerConnectionId).SendAsync("GameAlreadyFinished", new

                    {

                        gameId = gameId,

                        message = "La partida ya ha concluido.",

                        redirectTo = "/desk"

                    });

                }

                return;

            }



            var targetGame = games[numg];

            if (targetGame.HasPaidOut || targetGame.IsFinished || !targetGame.IsActive)

            {

                Console.WriteLine($"[ChangeGame1vs1] El juego {gameId} ya concluyó o fue liquidado.");

                if (!string.IsNullOrEmpty(callerConnectionId))

                {

                    await _staticHubContext.Clients.Client(callerConnectionId).SendAsync("GameAlreadyFinished", new

                    {

                        gameId = gameId,

                        message = "Esta partida ya ha concluido y fue liquidada.",

                        redirectTo = "/desk"

                    });

                }

                return;

            }



            // Debounce para evitar ejecuciones dobles si ambos clientes llaman ChangeGame1vs1 simultáneamente

            lock (_handChangeLock1vs1)

            {

                if (_lastHandChangeTime1vs1.TryGetValue(gameId, out DateTime lastChange) &&

                    !targetGame.IsHandTransitioning &&

                    (DateTime.UtcNow - lastChange).TotalMilliseconds < 2500)

                {

                    GameLogger.Log(gameId, "ChangeGame1vs1", "Ignorando llamada duplicada a ChangeGame1vs1 por debounce (2.5s).");

                    return;

                }

                _lastHandChangeTime1vs1[gameId] = DateTime.UtcNow;

            }



            // BLINDAJE: Si la mano aún está en pleno juego activo (hay carta en mesa o bazas en curso) y no está en transición oficial:

            if (!targetGame.IsHandTransitioning && (targetGame.CurrentLeadMove != null || targetGame.RoundOne > 0 || targetGame.RoundTwo > 0))

            {

                GameLogger.Log(gameId, "ChangeGame1vs1", "Ignorando ChangeGame1vs1: la mano aún está en pleno juego activo.");

                return;

            }



            // Alternancia estricta de la salida ("una y una")

            games[numg].HandStarter = (games[numg].HandStarter == 1) ? 2 : 1;

            games[numg].PlayerTurn = (games[numg].HandStarter == 1);

            games[numg].HandCount++;

            games[numg].LastTurnActionAt = DateTime.UtcNow;



            games[numg].Deck.RandomCards();

            games[numg].ShuffleCards_1vs1();

            games[numg].CurrentStake = 1;

            games[numg].LastStakeAsker = 0;

            games[numg].Ask369 = 0;

            games[numg].RoundOne = 0;

            games[numg].RoundTwo = 0;

            games[numg].CurrentLeadMove = null;

            games[numg].LeadPlayer = 0;

            games[numg].PendingAsk369Message = null;

            games[numg].IsHandTransitioning = false;



            // Asegurar que IdPOne e IdPTwo tengan las conexiones vivas más recientes de cada jugador

            lock (users)

            {

                var p1Active = users.FirstOrDefault(u => 

                    u.Id == games[numg].IdPOne ||

                    (!string.IsNullOrEmpty(games[numg].NamePOne) && string.Equals(u.Name?.Trim(), games[numg].NamePOne?.Trim(), StringComparison.OrdinalIgnoreCase))

                );

                if (p1Active != null && !string.IsNullOrEmpty(p1Active.Id))

                {

                    games[numg].IdPOne = p1Active.Id;

                    games[numg].P1DisconnectedAt = null;

                }

                var p2Active = users.FirstOrDefault(u => 

                    u.Id == games[numg].IdPTwo ||

                    (!string.IsNullOrEmpty(games[numg].NamePTwo) && string.Equals(u.Name?.Trim(), games[numg].NamePTwo?.Trim(), StringComparison.OrdinalIgnoreCase))

                );

                if (p2Active != null && !string.IsNullOrEmpty(p2Active.Id))

                {

                    games[numg].IdPTwo = p2Active.Id;

                    games[numg].P2DisconnectedAt = null;

                }

            }



            string POne = games[numg].IdPOne;

            string PTwo = games[numg].IdPTwo;

            string PThree = games[numg].InitHand;

            string PFour = (games[numg].HandStarter == 1 ? "1" : "0");

            string PFive = (games[numg].HandStarter == 2 ? "1" : "0");

            string PScore = $"-{games[numg].PointsOne}-{games[numg].PointsTwo}";



            if (!string.IsNullOrEmpty(POne))

            {

                GameMessage sentencePOne = new GameMessage

                {

                    game = gameId,

                    order = 87,

                    content = MaskInitHand1vs1(PThree, true) + "-" + PFour + PScore

                };

                Console.WriteLine($"[ChangeGame1vs1] Mano {games[numg].HandCount}: Salida corresponde a P{games[numg].HandStarter}. Enviando a POne ({POne})");

                await _staticHubContext.Clients.Client(POne).SendAsync("setChangeHand", sentencePOne);

                await _staticHubContext.Clients.Client(POne).SendAsync("GameHandUpdated1vs1", new

                {

                    game = gameId,

                    handCards = MaskInitHand1vs1(PThree, true),

                    handStarter = games[numg].HandStarter,

                    pointsOne = games[numg].PointsOne,

                    pointsTwo = games[numg].PointsTwo

                });

            }



            if (!string.IsNullOrEmpty(PTwo))

            {

                GameMessage sentencePTwo = new GameMessage

                {

                    game = gameId,

                    order = 87,

                    content = MaskInitHand1vs1(PThree, false) + "-" + PFive + PScore

                };

                Console.WriteLine($"[ChangeGame1vs1] Mano {games[numg].HandCount}: Salida corresponde a P{games[numg].HandStarter}. Enviando a PTwo ({PTwo})");

                await _staticHubContext.Clients.Client(PTwo).SendAsync("setChangeHand", sentencePTwo);

                await _staticHubContext.Clients.Client(PTwo).SendAsync("GameHandUpdated1vs1", new

                {

                    game = gameId,

                    handCards = MaskInitHand1vs1(PThree, false),

                    handStarter = games[numg].HandStarter,

                    pointsOne = games[numg].PointsOne,

                    pointsTwo = games[numg].PointsTwo

                });

            }



            if (games[numg].IsBotMatch)

            {

                bool botInTumba = games[numg].PointsTwo >= 9 || (games[numg].IsTumbaDeParaAtrasTwo && games[numg].PointsTwo == 8);

                if (botInTumba)

                {

                    _ = Task.Run(async () =>

                    {

                        await Task.Delay(1800);

                        int idx = FindGame1vs1(gameId);

                        if (idx >= 0 && idx < games.Count && games[idx].IsActive && !games[idx].IsFinished)

                        {

                            string p1 = games[idx].IdPOne;

                            if (!string.IsNullOrEmpty(p1))

                            {

                                await _staticHubContext.Clients.Client(p1).SendAsync("TumbaAcceptedNotice", new

                                {

                                    message = "El rival aceptó jugar la mano de Tumba."

                                });

                            }

                            await _staticHubContext.Clients.Group($"game1vs1_{gameId}").SendAsync("TumbaAcceptedNotice", new

                            {

                                message = "El rival aceptó jugar la mano de Tumba."

                            });



                            if (games[idx].HandStarter == 2)

                            {

                                await Task.Delay(1500);

                                await ExecuteBotMove1vs1(gameId);

                            }

                        }

                    });

                }

                else if (games[numg].HandStarter == 2)

                {

                    _ = Task.Run(async () =>

                    {

                        await Task.Delay(Random.Shared.Next(2400, 3600));

                        await ExecuteBotMove1vs1(gameId);

                    });

                }

            }

        }



        public async Task RequestNewHand1vs1(int gameId)

        {

            GameLogger.Log(gameId, "RequestNewHand1vs1", $"Invocado por Cliente: {Context.ConnectionId}");

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count)

            {

                await Clients.Caller.SendAsync("GameAlreadyFinished", new

                {

                    gameId = gameId,

                    message = "La partida ya ha concluido.",

                    redirectTo = "/desk"

                });

                return;

            }



            var targetGame = games[numg];

            if (targetGame.HasPaidOut || targetGame.IsFinished || !targetGame.IsActive)

            {

                await Clients.Caller.SendAsync("GameAlreadyFinished", new

                {

                    gameId = gameId,

                    message = "Esta partida ya ha concluido y fue liquidada.",

                    redirectTo = "/desk"

                });

                return;

            }



            string caller = Context.ConnectionId;

            var player = SearchPlayer(caller);

            if (player != null)

            {

                if (games[numg].NamePOne == player.Name)

                {

                    games[numg].IdPOne = caller;

                    games[numg].P1DisconnectedAt = null;

                }

                else if (games[numg].NamePTwo == player.Name)

                {

                    games[numg].IdPTwo = caller;

                    games[numg].P2DisconnectedAt = null;

                }

            }



            // Si la mano ya está en curso, repartida o tiene jugadas vivas, reenviar el estado existente en lugar de barajar de nuevo

            bool handAlreadyActive = !targetGame.IsHandTransitioning && (targetGame.RoundOne > 0 || targetGame.RoundTwo > 0 || targetGame.CurrentLeadMove != null || (targetGame.CardsOne.Count > 0 && targetGame.CardsTwo.Count > 0));

            if (handAlreadyActive && !string.IsNullOrEmpty(targetGame.InitHand))

            {

                string pOne = targetGame.IdPOne;

                string pTwo = targetGame.IdPTwo;

                string pThree = targetGame.InitHand;

                string pScore = $"-{targetGame.PointsOne}-{targetGame.PointsTwo}";



                if (caller == pOne)

                {

                    string pFour = (targetGame.HandStarter == 1 ? "1" : "0");

                    GameMessage sentencePOne = new GameMessage

                    {

                        game = gameId,

                        order = 87,

                        content = MaskInitHand1vs1(pThree, true) + "-" + pFour + pScore

                    };

                    await Clients.Caller.SendAsync("setChangeHand", sentencePOne);

                    await Clients.Caller.SendAsync("GameHandUpdated1vs1", new

                    {

                        game = gameId,

                        handCards = MaskInitHand1vs1(pThree, true),

                        handStarter = targetGame.HandStarter,

                        pointsOne = targetGame.PointsOne,

                        pointsTwo = targetGame.PointsTwo

                    });

                    if (targetGame.CurrentLeadMove != null)

                    {

                        await Clients.Caller.SendAsync("ResponseCard1vs1", targetGame.CurrentLeadMove);

                    }

                    Console.WriteLine($"[RequestNewHand1vs1] Mano activa preservada y reenviada a POne ({caller}) sin rebarajar.");

                    return;

                }

                else if (caller == pTwo)

                {

                    string pFive = (targetGame.HandStarter == 2 ? "1" : "0");

                    GameMessage sentencePTwo = new GameMessage

                    {

                        game = gameId,

                        order = 87,

                        content = MaskInitHand1vs1(pThree, false) + "-" + pFive + pScore

                    };

                    await Clients.Caller.SendAsync("setChangeHand", sentencePTwo);

                    await Clients.Caller.SendAsync("GameHandUpdated1vs1", new

                    {

                        game = gameId,

                        handCards = MaskInitHand1vs1(pThree, false),

                        handStarter = targetGame.HandStarter,

                        pointsOne = targetGame.PointsOne,

                        pointsTwo = targetGame.PointsTwo

                    });

                    if (targetGame.CurrentLeadMove != null)

                    {

                        await Clients.Caller.SendAsync("ResponseCard1vs1", targetGame.CurrentLeadMove);

                    }

                    Console.WriteLine($"[RequestNewHand1vs1] Mano activa preservada y reenviada a PTwo ({caller}) sin rebarajar.");

                    return;

                }

            }



            var move = new GameMessage { game = gameId, order = 90, content = "" };

            await ChangeGame1vs1(move);

        }



        public async Task RequestRevancha1vs1(int gameId, string requesterName)

        {

            GameLogger.Log(gameId, "RequestRevancha1vs1", $"Invocado por Cliente: {Context.ConnectionId}, Nombre: {requesterName}");

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count) return;



            var g = games[numg];

            string caller = Context.ConnectionId;

            bool callerIsP1 = (caller == g.IdPOne);

            int callerNum = callerIsP1 ? 1 : 2;

            string targetOpp = callerIsP1 ? g.IdPTwo : g.IdPOne;

            string reqName = !string.IsNullOrWhiteSpace(requesterName)

                ? requesterName

                : (callerIsP1 ? (!string.IsNullOrEmpty(g.NamePOne) ? g.NamePOne : "Tu rival")

                              : (!string.IsNullOrEmpty(g.NamePTwo) ? g.NamePTwo : "Tu rival"));



            // 1. CASO CONTRA BOT VIRTUAL (COMPORTAMIENTO HUMANO REALISTA: A VECES ACEPTA, A VECES RECHAZA):

            if (g.IsBotMatch)

            {
                string botName = !string.IsNullOrWhiteSpace(g.NamePTwo) ? g.NamePTwo : "Tu contrincante";
                await Clients.Caller.SendAsync("RevanchaRequestedPending1vs1", new { requesterName = reqName });

                // Tiempo de respuesta humano variable (1.7s a 3.6s) pensando si acepta o se retira de la mesa
                int humanThinkDelayMs = Random.Shared.Next(1700, 3601);
                await Task.Delay(humanThinkDelayMs);

                // Verificar si el jugador aún tiene monedas suficientes para cubrir la apuesta de la revancha
                bool hasEnoughCoinsForRematch = true;
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    int uId = g.PlayerOne;
                    if (uId <= 0 && !string.IsNullOrEmpty(g.UserIdPOne)) int.TryParse(g.UserIdPOne, out uId);
                    string cleanName = (g.NamePOne ?? "").Trim().ToLowerInvariant();
                    var dbUser = await db.Users.FirstOrDefaultAsync(u => (uId > 0 && u.Id == uId) || (!string.IsNullOrEmpty(cleanName) && u.Username.ToLower() == cleanName));
                    if (dbUser != null && dbUser.Coins < g.Coins)
                    {
                        hasEnoughCoinsForRematch = false;
                    }
                }
                catch { }

                // Probabilidad realista de aceptación según cuántas revanchas llevan en la misma sala:
                // - 1ra revancha (BotRematchCount == 0): 55% acepta / 45% rechaza
                // - 2da revancha seguida (BotRematchCount == 1): 30% acepta / 70% rechaza
                // - 3ra revancha seguida (BotRematchCount >= 2): 0% acepta (100% rechaza y sale al lobby)
                double acceptProbability = g.BotRematchCount switch
                {
                    0 => 0.55,
                    1 => 0.30,
                    _ => 0.0
                };

                bool botAcceptsRematch = hasEnoughCoinsForRematch && (Random.Shared.NextDouble() < acceptProbability);

                if (botAcceptsRematch)
                {
                    g.BotRematchCount++;
                    GameLogger.Log(gameId, "RequestRevancha1vs1", $"Bot '{botName}' ACEPTÓ la revancha #{g.BotRematchCount} tras {humanThinkDelayMs}ms.");
                    await ExecuteAcceptRevancha1vs1(gameId, botName);
                }
                else
                {
                    g.RematchRequestedBy = 0;
                    g.RematchRequestedAt = null;
                    GameLogger.Log(gameId, "RequestRevancha1vs1", $"Bot '{botName}' RECHAZÓ la revancha (RevanchasPrevias={g.BotRematchCount}, SaldoSuficiente={hasEnoughCoinsForRematch}) tras {humanThinkDelayMs}ms.");
                    await Clients.Group($"game1vs1_{gameId}").SendAsync("RevanchaRejected1vs1", new { responderName = botName });
                    await Clients.Caller.SendAsync("RevanchaRejected1vs1", new { responderName = botName });
                }

                return;

            }



            if (string.IsNullOrEmpty(targetOpp))

            {

                await Clients.Caller.SendAsync("RevanchaRejected1vs1", new { responderName = "El contrincante (desconectado)" });

                return;

            }



            // 2. CASO PETICIÓN MUTUA SIMULTÁNEA: Si el rival ya había pedido revancha recientemente (< 35s),

            // ¡ambos quieren jugar de nuevo! Se activa aceptación mutua automática sin deadlocks.

            if (g.RematchRequestedBy != 0 && g.RematchRequestedBy != callerNum &&

                g.RematchRequestedAt.HasValue && (DateTime.UtcNow - g.RematchRequestedAt.Value).TotalSeconds < 35)

            {

                GameLogger.Log(gameId, "RequestRevancha1vs1", "Ambos jugadores solicitaron revancha simultáneamente. Aceptación mutua automática activada.");

                await ExecuteAcceptRevancha1vs1(gameId, reqName);

                return;

            }



            // 3. CASO REPETIDO POR EL MISMO JUGADOR: Ya está pendiente

            if (g.RematchRequestedBy == callerNum &&

                g.RematchRequestedAt.HasValue && (DateTime.UtcNow - g.RematchRequestedAt.Value).TotalSeconds < 35)

            {

                await Clients.Caller.SendAsync("RevanchaRequestedPending1vs1", new { requesterName = reqName });

                return;

            }



            // 4. NUEVA PETICIÓN DE REVANCHA HUMANO vs HUMANO:

            g.RematchRequestedBy = callerNum;

            g.RematchRequestedAt = DateTime.UtcNow;



            // Confirmar al solicitante que la petición está en curso

            await Clients.Caller.SendAsync("RevanchaRequestedPending1vs1", new { requesterName = reqName });



            // Enviar inmediatamente la notificación de aceptación al oponente

            await Clients.Client(targetOpp).SendAsync("RevanchaRequested1vs1", new

            {

                gameId = gameId,

                requesterName = reqName

            });

        }



        public async Task AnswerRevancha1vs1(int gameId, bool accepted, string responderName)

        {

            GameLogger.Log(gameId, "AnswerRevancha1vs1", $"Invocado por Cliente: {Context.ConnectionId}, Aceptado: {accepted}, Nombre: {responderName}");

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count) return;



            var g = games[numg];

            string caller = Context.ConnectionId;

            bool callerIsP1 = (caller == g.IdPOne);

            string targetOpp = callerIsP1 ? g.IdPTwo : g.IdPOne;

            string respName = !string.IsNullOrWhiteSpace(responderName)

                ? responderName

                : (callerIsP1 ? (!string.IsNullOrEmpty(g.NamePOne) ? g.NamePOne : "Tu rival")

                              : (!string.IsNullOrEmpty(g.NamePTwo) ? g.NamePTwo : "Tu rival"));



            if (!accepted)

            {

                g.RematchRequestedBy = 0;

                g.RematchRequestedAt = null;

                if (!string.IsNullOrEmpty(targetOpp))

                {

                    await Clients.Client(targetOpp).SendAsync("RevanchaRejected1vs1", new { responderName = respName });

                }

                await Clients.Caller.SendAsync("RevanchaRejected1vs1", new { responderName = respName });

                return;

            }



            await ExecuteAcceptRevancha1vs1(gameId, respName);

        }



        private async Task ExecuteAcceptRevancha1vs1(int gameId, string responderName)

        {

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count) return;



            var g = games[numg];



            // Reiniciar estado completo para la revancha 1vs1

            g.RematchRequestedBy = 0;

            g.RematchRequestedAt = null;

            g.HasPaidOut = false;

            g.IsFinished = false;

            g.PointsOne = 0;

            g.PointsTwo = 0;

            g.RoundOne = 0;

            g.RoundTwo = 0;

            g.CurrentStake = 1;

            g.LastStakeAsker = 0;

            g.Ask369 = 0;

            g.PendingAsk369Message = null;

            g.CurrentLeadMove = null;

            g.CardPlayed = new Card();

            g.IsHandTransitioning = false;

            g.IsTumbaOne = false;

            g.IsTumbaTwo = false;

            g.IsTumbaDeParaAtrasOne = false;

            g.IsTumbaDeParaAtrasTwo = false;

            g.HandStarter = 1;

            g.HandCount = 1;

            g.PlayerTurn = true;

            g.IsActive = true;

            g.LastTurnActionAt = DateTime.UtcNow;



            if (g.IsBotMatch)
            {
                // En partidas de torneo: siempre 50/50 puro, sin defensa de la casa ni rachas forzadas
                if (!string.IsNullOrEmpty(g.RoomName) && g.RoomName.StartsWith("sala-torneo-", StringComparison.OrdinalIgnoreCase))
                {
                    g.BotDifficulty = "facil";
                    g.UserBalanceMode = UserBotBalanceMode.Normal;
                    g.IsTargetedForStabilization = false;
                    g.MustFavorUserToBreakStreak = false;
                    g.MustFavorBotToBreakStreak = false;
                }
                else
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    int uId = g.PlayerOne;
                    if (uId <= 0 && !string.IsNullOrEmpty(g.UserIdPOne)) int.TryParse(g.UserIdPOne, out uId);
                    string cleanName = (g.NamePOne ?? "").Trim().ToLowerInvariant();

                    var userRecord = await db.Users.FirstOrDefaultAsync(u => (uId > 0 && u.Id == uId) || (!string.IsNullOrEmpty(cleanName) && u.Username.ToLower() == cleanName));
                    string userCustomDiff = userRecord?.BotDifficulty?.Trim().ToLowerInvariant() ?? "";
                    string adminGlobalDiff = (GamePlayOneVsOne.BotDifficultyMode ?? "medio").Trim().ToLowerInvariant();
                    string effectiveDiff = (!string.IsNullOrEmpty(userCustomDiff) && (userCustomDiff == "facil" || userCustomDiff == "medio" || userCustomDiff == "dificil" || userCustomDiff == "favor_jugador" || userCustomDiff == "favorecido" || userCustomDiff == "favor_40_60"))
                        ? userCustomDiff
                        : adminGlobalDiff;

                    var userBotMatches = await db.BotMatchRecords
                        .Where(m => (uId > 0 && m.UserId == uId) || (m.Username != null && m.Username.ToLower() == cleanName))
                        .OrderByDescending(m => m.CreatedAt)
                        .Take(50)
                        .ToListAsync();

                    int consecutiveUserWins = 0;
                    int consecutiveBotWins = 0;
                    if (userBotMatches.Count > 0 && userBotMatches[0].UserWon)
                    {
                        foreach (var m in userBotMatches) { if (m.UserWon) consecutiveUserWins++; else break; }
                    }
                    else if (userBotMatches.Count > 0 && !userBotMatches[0].UserWon)
                    {
                        foreach (var m in userBotMatches) { if (!m.UserWon) consecutiveBotWins++; else break; }
                    }

                    int userNetProfitAgainstBot = userBotMatches.Sum(m => m.CoinsWon) - userBotMatches.Sum(m => m.CoinsLost);
                    g.UserNetCoinsAgainstBot = userNetProfitAgainstBot;

                    var vzlaNow = Classes.VenezuelaTime.Now;
                    var todayVzlaStartUtc = vzlaNow.Date.AddHours(4);
                    var todayVzlaEndUtc = todayVzlaStartUtc.AddDays(1);
                    var todayMatches = userBotMatches.Where(m => m.CreatedAt >= todayVzlaStartUtc && m.CreatedAt < todayVzlaEndUtc).ToList();
                    int userTodayNetProfit = todayMatches.Sum(m => m.CoinsWon) - todayMatches.Sum(m => m.CoinsLost);

                    int userWinsForRisk = userRecord?.Wins ?? int.MaxValue;
                    string diffModeForStreak = (effectiveDiff is "favor_jugador" or "favorecido" or "favor_40_60")
                        ? "favor_jugador"
                        : (effectiveDiff == "facil" ? "facil" : (effectiveDiff == "medio" ? "medio" : "dificil"));

                    int currentBet = g.Coins;
                    bool isHouseMoneyAtRisk = EvaluateHouseMoneyAtRisk(
                        diffModeForStreak,
                        currentBet,
                        userNetProfitAgainstBot,
                        userTodayNetProfit,
                        userBotMatches.Count,
                        userWinsForRisk);

                    var (mustFavorUser, mustFavorBot) = CalculateOrganicStreakDecision(
                        diffModeForStreak,
                        consecutiveUserWins,
                        consecutiveBotWins,
                        isHouseMoneyAtRisk);

                    g.MustFavorUserToBreakStreak = mustFavorUser;
                    g.MustFavorBotToBreakStreak = mustFavorBot;
                    g.BotDifficulty = diffModeForStreak;
                    g.UserBalanceMode = diffModeForStreak == "medio" ? UserBotBalanceMode.BalancedGradualEdge : (diffModeForStreak == "dificil" ? UserBotBalanceMode.DefendHouse : UserBotBalanceMode.Normal);
                    g.IsTargetedForStabilization = (diffModeForStreak == "dificil");
                    Console.WriteLine($"[Revancha1vs1Bot] Recalibrado en vivo para {g.NamePOne}: Modo={diffModeForStreak}, FavorUser={mustFavorUser}, FavorBot={mustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Revancha1vs1Bot] Error al recalibrar en revancha: {ex.Message}");
                }
            }

            g.Deck = new SpanishCards();

            g.Deck.RandomCards();

            g.ShuffleCards_1vs1();



            // Notificar aceptación

            await Clients.Group($"game1vs1_{gameId}").SendAsync("RevanchaAccepted1vs1", new

            {

                gameId = gameId,

                responderName = responderName

            });



            // Enviar reparto de mano inicial de la revancha a ambos jugadores

            string POne = g.IdPOne;

            string PTwo = g.IdPTwo;

            string PThree = g.InitHand;

            string PFour = "1";

            string PFive = "0";

            string PScore = "-0-0";



            if (!string.IsNullOrEmpty(POne))

            {

                GameMessage sentencePOne = new GameMessage

                {

                    game = gameId,

                    order = 87,

                    content = MaskInitHand1vs1(PThree, true) + "-" + PFour + PScore

                };

                await Clients.Client(POne).SendAsync("setChangeHand", sentencePOne);

                await Clients.Client(POne).SendAsync("GameHandUpdated1vs1", new

                {

                    game = gameId,

                    handCards = MaskInitHand1vs1(PThree, true),

                    handStarter = 1,

                    pointsOne = 0,

                    pointsTwo = 0

                });

            }



            if (!string.IsNullOrEmpty(PTwo) && !g.IsBotMatch)

            {

                GameMessage sentencePTwo = new GameMessage

                {

                    game = gameId,

                    order = 87,

                    content = MaskInitHand1vs1(PThree, false) + "-" + PFive + PScore

                };

                await Clients.Client(PTwo).SendAsync("setChangeHand", sentencePTwo);

                await Clients.Client(PTwo).SendAsync("GameHandUpdated1vs1", new

                {

                    game = gameId,

                    handCards = MaskInitHand1vs1(PThree, false),

                    handStarter = 1,

                    pointsOne = 0,

                    pointsTwo = 0

                });

            }

        }



        public async Task RejoinGame1vs1(int gameId, bool isPlayerOne)

        {

            Console.WriteLine($"[RejoinGame1vs1] Cliente: {Context.ConnectionId}, Juego: {gameId}, EsP1: {isPlayerOne}");

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count)

            {

                await Clients.Client(Context.ConnectionId).SendAsync("GameAlreadyFinished", new

                {

                    gameId = gameId,

                    message = "La partida ya no existe o ha concluido.",

                    redirectTo = "/desk"

                });

                return;

            }



            var targetGame = games[numg];

            if (targetGame.HasPaidOut || targetGame.IsFinished || !targetGame.IsActive)

            {

                Console.WriteLine($"[RejoinGame1vs1] RECHAZADO: El juego {gameId} ya concluyó o fue liquidado.");

                await Clients.Client(Context.ConnectionId).SendAsync("GameAlreadyFinished", new

                {

                    gameId = gameId,

                    message = "Esta partida ya ha concluido y fue liquidada.",

                    redirectTo = "/desk"

                });

                return;

            }



            if (targetGame.PointsOne < 9 && targetGame.PointsTwo < 9)

            {

                targetGame.IsActive = true;

            }



            if (targetGame.IsBotMatch)
            {
                isPlayerOne = true;
            }
            else
            {
                if (Context.ConnectionId == targetGame.IdPOne) isPlayerOne = true;
                else if (Context.ConnectionId == targetGame.IdPTwo) isPlayerOne = false;
                else if (isPlayerOne && !string.IsNullOrEmpty(targetGame.IdPOne) && targetGame.P1DisconnectedAt == null && !string.IsNullOrEmpty(targetGame.IdPTwo) && targetGame.P2DisconnectedAt != null)
                    isPlayerOne = false;
                else if (!isPlayerOne && !string.IsNullOrEmpty(targetGame.IdPTwo) && targetGame.P2DisconnectedAt == null && !string.IsNullOrEmpty(targetGame.IdPOne) && targetGame.P1DisconnectedAt != null)
                    isPlayerOne = true;
            }



            if (isPlayerOne)

            {

                games[numg].IdPOne = Context.ConnectionId;

                games[numg].P1DisconnectedAt = null;

            }

            else

            {

                games[numg].IdPTwo = Context.ConnectionId;

                games[numg].P2DisconnectedAt = null;

            }



            await Groups.AddToGroupAsync(Context.ConnectionId, $"game1vs1_{gameId}");



            string targetOpp = isPlayerOne ? games[numg].IdPTwo : games[numg].IdPOne;

            if (!string.IsNullOrEmpty(targetOpp))

            {

                await Clients.Client(targetOpp).SendAsync("OpponentReconnected1vs1", new

                {

                    opponentConnectionId = Context.ConnectionId,

                    isPlayerOne = isPlayerOne

                });

            }



            // Sincronización autoritativa completa de la partida al reconectado

            int myPoints = isPlayerOne ? games[numg].PointsOne : games[numg].PointsTwo;

            int oppPoints = isPlayerOne ? games[numg].PointsTwo : games[numg].PointsOne;

            int myRounds = isPlayerOne ? games[numg].RoundOne : games[numg].RoundTwo;

            int oppRounds = isPlayerOne ? games[numg].RoundTwo : games[numg].RoundOne;

            bool isMyTurn = isPlayerOne ? games[numg].PlayerTurn : !games[numg].PlayerTurn;



            var myRemainingCards = isPlayerOne ? targetGame.CardsOne : targetGame.CardsTwo;

            var remainingIds = myRemainingCards != null ? myRemainingCards.Select(c => c.Id).ToList() : new List<int>();

            int lifeCardId = targetGame.Life != null ? targetGame.Life.Id : -1;



            await Clients.Client(Context.ConnectionId).SendAsync("GameStateSync1vs1", new

            {

                gameId = gameId,

                isPlayerOne = isPlayerOne,

                pointsOwn = myPoints,

                pointsOpp = oppPoints,

                roundsOwn = myRounds,

                roundsOpp = oppRounds,

                isMyTurn = isMyTurn,

                currentStake = games[numg].CurrentStake > 0 ? games[numg].CurrentStake : 1,

                lastStakeAsker = games[numg].LastStakeAsker,

                handCount = games[numg].HandCount,

                hasLeadMove = games[numg].CurrentLeadMove != null,

                leadMove = games[numg].CurrentLeadMove,

                pendingAsk = games[numg].PendingAsk369Message,

                lifeCardId = lifeCardId,

                remainingCardIds = remainingIds

            });



            // Sincronización proactiva: si hay una carta de salida (orden 84) en la mesa, entregársela al reconectado

            if (games[numg].CurrentLeadMove != null)

            {

                Console.WriteLine($"[RejoinGame1vs1] Entregando carta de mesa en curso a {Context.ConnectionId}: {games[numg].CurrentLeadMove.content}");

                await Clients.Client(Context.ConnectionId).SendAsync("ResponseCard1vs1", games[numg].CurrentLeadMove);

            }



            // Si hay un reto de Pedir pendiente para este jugador, entregárselo

            if (games[numg].PendingAsk369Message != null && games[numg].LastStakeAsker != (isPlayerOne ? 1 : 2))

            {

                Console.WriteLine($"[RejoinGame1vs1] Entregando reto de Pedir pendiente a reconectado");

                await Clients.Client(Context.ConnectionId).SendAsync("Asked369Game", games[numg].PendingAsk369Message);

            }

        }



        /// <summary>

        /// Sincronización instantánea de la mesa ante microcortes o paquetes perdidos.

        /// </summary>

        public async Task SyncTable1vs1(int gameId)

        {

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count)

            {

                await Clients.Caller.SendAsync("GameAlreadyFinished", new

                {

                    gameId = gameId,

                    message = "La partida ya ha concluido.",

                    redirectTo = "/desk"

                });

                return;

            }

            var targetGame = games[numg];

            if (targetGame.HasPaidOut || targetGame.IsFinished)

            {

                await Clients.Caller.SendAsync("GameAlreadyFinished", new

                {

                    gameId = gameId,

                    message = "Esta partida ya ha concluido y fue liquidada.",

                    redirectTo = "/desk"

                });

                return;

            }

            if (!targetGame.IsActive)

            {

                if (targetGame.PointsOne < 9 && targetGame.PointsTwo < 9)

                {

                    targetGame.IsActive = true;

                }

                else

                {

                    await Clients.Caller.SendAsync("GameAlreadyFinished", new

                    {

                        gameId = gameId,

                        message = "Esta partida ya ha concluido y fue liquidada.",

                        redirectTo = "/desk"

                    });

                    return;

                }

            }



            await Groups.AddToGroupAsync(Context.ConnectionId, $"game1vs1_{gameId}");



            bool isP1 = (Context.ConnectionId == games[numg].IdPOne);

            bool isP2 = (Context.ConnectionId == games[numg].IdPTwo);

            bool isCallerP1 = games[numg].IsBotMatch || isP1 || (!isP2 && games[numg].NamePOne == SearchPlayer(Context.ConnectionId)?.Name);



            // Re-vincular socket activo y limpiar estado de desconexión

            if (isCallerP1)

            {

                games[numg].IdPOne = Context.ConnectionId;

                games[numg].P1DisconnectedAt = null;

            }

            else

            {

                games[numg].IdPTwo = Context.ConnectionId;

                games[numg].P2DisconnectedAt = null;

            }



            // Proactividad Anti-Stuck: Si es partida contra bot y el bot está en su turno sin jugar por >6s (sin ejecución activa), rescatarlo
            if (games[numg].IsBotMatch && !games[numg].PlayerTurn && !games[numg].IsFinished && games[numg].IsActive && !_botActingGames.ContainsKey(gameId))
            {
                var botDelay = (DateTime.UtcNow - games[numg].LastTurnActionAt).TotalSeconds;
                if (botDelay >= 6)
                {
                    Console.WriteLine($"[SyncTable1vs1] Rescatando bot '{games[numg].NamePTwo}' inactivo por {botDelay:F1}s en juego {gameId}...");
                    games[numg].LastTurnActionAt = DateTime.UtcNow;
                    _ = Task.Run(async () => await ExecuteBotMove1vs1(gameId));
                }
            }



            // Notificar al oponente que su rival ha reconectado activamente para cerrar el modal de gracia

            string otherPlayerSocket = isCallerP1 ? games[numg].IdPTwo : games[numg].IdPOne;

            if (!string.IsNullOrEmpty(otherPlayerSocket))

            {

                _ = Clients.Client(otherPlayerSocket).SendAsync("OpponentReconnected1vs1", new

                {

                    gameId = gameId,

                    opponentConnectionId = Context.ConnectionId

                });

            }



            int myPoints = isCallerP1 ? games[numg].PointsOne : games[numg].PointsTwo;

            int oppPoints = isCallerP1 ? games[numg].PointsTwo : games[numg].PointsOne;

            bool isMyTurn = isCallerP1 ? games[numg].PlayerTurn : !games[numg].PlayerTurn;



            int callerPlayerNum = isCallerP1 ? 1 : 2;
            bool hasLeadMove = games[numg].CurrentLeadMove != null;
            bool isOpponentLead = hasLeadMove && games[numg].LeadPlayer != callerPlayerNum;

            await Clients.Client(Context.ConnectionId).SendAsync("GameStateSync1vs1", new
            {
                gameId = gameId,
                isPlayerOne = isCallerP1,
                pointsOwn = myPoints,
                pointsOpp = oppPoints,
                isMyTurn = isMyTurn,
                currentStake = games[numg].CurrentStake > 0 ? games[numg].CurrentStake : 1,
                lastStakeAsker = games[numg].LastStakeAsker,
                hasLeadMove = hasLeadMove,
                leadPlayer = games[numg].LeadPlayer,
                isOpponentLead = isOpponentLead,
                isHandTransitioning = games[numg].IsHandTransitioning,
                lifeCardId = games[numg].Life?.Id ?? -1,
                leadMove = games[numg].CurrentLeadMove,
                pendingAsk = games[numg].PendingAsk369Message
            });

            if (isOpponentLead && games[numg].CurrentLeadMove != null)
            {
                Console.WriteLine($"[SyncTable1vs1] Sincronizando carta activa del rival hacia {Context.ConnectionId}: {games[numg].CurrentLeadMove.content}");
                await Clients.Client(Context.ConnectionId).SendAsync("ResponseCard1vs1", games[numg].CurrentLeadMove);
            }



            if (games[numg].PendingAsk369Message != null)

            {

                if (games[numg].LastStakeAsker != (isCallerP1 ? 1 : 2))

                {

                    await Clients.Client(Context.ConnectionId).SendAsync("Asked369Game", games[numg].PendingAsk369Message);

                }

            }

        }



        public async Task PassTumba1vs1(GameMessage move)

        {

            GameLogger.Log(move.game, "PassTumba1vs1", $"Cliente: {Context.ConnectionId}");

            int numg = FindGame1vs1(move.game);

            if (numg < 0 || numg >= games.Count) return;



            string caller = Context.ConnectionId;

            bool callerIsP1 = (caller == games[numg].IdPOne);



            int oldP1 = games[numg].PointsOne;

            int oldP2 = games[numg].PointsTwo;



            if (callerIsP1)

            {

                games[numg].PointsOne = Math.Max(0, games[numg].PointsOne - 1);

                games[numg].PointsTwo += 1;

            }

            else

            {

                games[numg].PointsTwo = Math.Max(0, games[numg].PointsTwo - 1);

                games[numg].PointsOne += 1;

            }

            games[numg].UpdateTumbaStatus(oldP1, oldP2);



            string p1Score = games[numg].PointsOne.ToString();

            string p2Score = games[numg].PointsTwo.ToString();



            await Clients.Client(games[numg].IdPOne).SendAsync("TumbaPassedNotice", new

            {

                passedByMe = callerIsP1,

                pointsOne = p1Score,

                pointsTwo = p2Score,

                message = callerIsP1 ? "Pasaste en Tumba (-1 piedra para ti, +1 para el rival)" : "¡El rival pasó en Tumba! (+1 piedra para ti, -1 para él)"

            });



            await Clients.Client(games[numg].IdPTwo).SendAsync("TumbaPassedNotice", new

            {

                passedByMe = !callerIsP1,

                pointsOne = p1Score,

                pointsTwo = p2Score,

                message = !callerIsP1 ? "Pasaste en Tumba (-1 piedra para ti, +1 para el rival)" : "¡El rival pasó en Tumba! (+1 piedra para ti, -1 para él)"

            });



            // Repartir la nueva mano

            games[numg].Deck.RandomCards();

            games[numg].ShuffleCards_1vs1();

            games[numg].HandStarter = (games[numg].HandStarter == 1) ? 2 : 1;

            games[numg].PlayerTurn = (games[numg].HandStarter == 1);

            games[numg].HandCount++;

            games[numg].LastTurnActionAt = DateTime.UtcNow;

            games[numg].CurrentStake = 1;

            games[numg].LastStakeAsker = 0;

            games[numg].Ask369 = 0;

            games[numg].RoundOne = 0;

            games[numg].RoundTwo = 0;



            string POne = games[numg].IdPOne;

            string PTwo = games[numg].IdPTwo;

            string PThree = games[numg].InitHand;

            string PFour = (games[numg].HandStarter == 1 ? "1" : "0");

            string PFive = (games[numg].HandStarter == 2 ? "1" : "0");

            string PScore = $"-{games[numg].PointsOne}-{games[numg].PointsTwo}";



            if (!string.IsNullOrEmpty(POne))

            {

                GameMessage sentencePOne = new GameMessage

                {

                    game = move.game,

                    order = 87,

                    content = MaskInitHand1vs1(PThree, true) + "-" + PFour + PScore

                };

                await Clients.Client(POne).SendAsync("setChangeHand", sentencePOne);

                await Clients.Client(POne).SendAsync("GameHandUpdated1vs1", new

                {

                    game = move.game,

                    handCards = MaskInitHand1vs1(PThree, true),

                    handStarter = games[numg].HandStarter,

                    pointsOne = games[numg].PointsOne,

                    pointsTwo = games[numg].PointsTwo

                });

            }



            if (!string.IsNullOrEmpty(PTwo))

            {

                GameMessage sentencePTwo = new GameMessage

                {

                    game = move.game,

                    order = 87,

                    content = MaskInitHand1vs1(PThree, false) + "-" + PFive + PScore

                };

                await Clients.Client(PTwo).SendAsync("setChangeHand", sentencePTwo);

                await Clients.Client(PTwo).SendAsync("GameHandUpdated1vs1", new

                {

                    game = move.game,

                    handCards = MaskInitHand1vs1(PThree, false),

                    handStarter = games[numg].HandStarter,

                    pointsOne = games[numg].PointsOne,

                    pointsTwo = games[numg].PointsTwo

                });

            }

        }



        public async Task AcceptTumba1vs1(GameMessage move)

        {

            GameLogger.Log(move.game, "AcceptTumba1vs1", $"Cliente: {Context.ConnectionId}");

            int numg = FindGame1vs1(move.game);

            if (numg < 0 || numg >= games.Count) return;

            games[numg].LastTurnActionAt = DateTime.UtcNow;



            string caller = Context.ConnectionId;

            bool callerIsP1 = (caller == games[numg].IdPOne);

            string otherPlayer = callerIsP1 ? games[numg].IdPTwo : games[numg].IdPOne;



            if (!string.IsNullOrEmpty(otherPlayer))

            {

                await Clients.Client(otherPlayer).SendAsync("TumbaAcceptedNotice", new

                {

                    message = "El rival aceptó jugar la mano de Tumba."

                });

            }

            await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("TumbaAcceptedNotice", new

            {

                message = "El rival aceptó jugar la mano de Tumba."

            });



            // Si el rival es BOT y el BOT debe salir de mano (Lead) pero aún no ha jugado, activar su turno tras aceptación:

            if (games[numg].IsBotMatch && games[numg].HandStarter == 2 && games[numg].CurrentLeadMove == null)

            {

                _ = Task.Run(async () =>

                {

                    await Task.Delay(1800);

                    await ExecuteBotMove1vs1(move.game);

                });

            }

        }



        public async Task GetGame1vs1(GameMessage move)

        {

            Console.WriteLine($"GetGame1vs1. Cliente: {Context.ConnectionId}, Orden: {move}");

            string PZero = move.content;

            bool PFlag = move.order == 91 ? true : false;

            int Place = FindGame1vs1(PZero, PFlag);

            GameMessage sentence = new GameMessage();

            sentence.game = games[Place].Id;

            sentence.order = PFlag ? 93 : 94;

            sentence.content = MaskInitHand1vs1(games[Place].InitHand, PFlag);

            await Clients.Client(Context.ConnectionId).SendAsync("DealGame1vs1", sentence);

        }



        public async Task GetInitHand(int id, bool flag)

        {

            Console.WriteLine($"GetInitHandGame1vs1. Cliente: {Context.ConnectionId}, Juego: {id}, Flag: {flag}");

            int numg = FindGame1vs1(id);

            if (numg < 0 || numg >= games.Count)

            {

                Console.WriteLine($"[GetInitHand] Partida {id} no encontrada en memoria. Notificando GameAlreadyFinished al cliente {Context.ConnectionId}.");

                await Clients.Client(Context.ConnectionId).SendAsync("GameAlreadyFinished", new

                {

                    gameId = id,

                    message = "La partida no existe o ya ha concluido.",

                    redirectTo = "/desk"

                });

                return;

            }



            var g = games[numg];

            if (g.HasPaidOut || g.IsFinished || !g.IsActive)

            {

                Console.WriteLine($"[GetInitHand] Partida {id} ya finalizada o liquidada. Notificando GameAlreadyFinished al cliente {Context.ConnectionId}.");

                await Clients.Client(Context.ConnectionId).SendAsync("GameAlreadyFinished", new

                {

                    gameId = id,

                    message = "Esta partida ya ha concluido y fue liquidada.",

                    redirectTo = "/desk"

                });

                return;

            }



            // Si la partida ya está en curso (jugadas realizadas, puntos sumados o cartas lanzadas),

            // NO volver a repartir ni mandar SetInitHand. Reconectar con las mismas cartas existentes:

            bool isGameInProgress = g.HandCount > 1 || 

                                    g.PointsOne > 0 || g.PointsTwo > 0 || 

                                    g.CurrentLeadMove != null || 

                                    (g.CardsOne != null && g.CardsOne.Count < 3) || 

                                    (g.CardsTwo != null && g.CardsTwo.Count < 3);



            if (isGameInProgress)

            {

                Console.WriteLine($"[GetInitHand] Partida {id} ya está en curso. Reconectando y preservando exactamente las mismas cartas.");

                await RejoinGame1vs1(id, flag);

                return;

            }



            await Groups.AddToGroupAsync(Context.ConnectionId, $"game1vs1_{id}");

            string PZero = FindInitHand(id);



            // Actualizar ConnectionId activo del cliente en la partida y reiniciar contadores de desconexión

            if (games[numg].IsBotMatch)
            {
                flag = true;
            }
            else
            {
                if (Context.ConnectionId == games[numg].IdPOne) flag = true;
                else if (Context.ConnectionId == games[numg].IdPTwo) flag = false;
            }



            if (flag)

            {

                games[numg].IdPOne = Context.ConnectionId;

                games[numg].P1DisconnectedAt = null;

            }

            else

            {

                games[numg].IdPTwo = Context.ConnectionId;

                games[numg].P2DisconnectedAt = null;

            }



            if (games[numg].IsBotMatch)

            {

                games[numg].P2DisconnectedAt = null;

            }



            string targetOpp = flag ? games[numg].IdPTwo : games[numg].IdPOne;

            if (!string.IsNullOrEmpty(targetOpp))

            {

                await Clients.Client(targetOpp).SendAsync("OpponentConnectionUpdated", new

                {

                    newConnectionId = Context.ConnectionId,

                    isPlayerOne = flag

                });

            }



            int p1 = (numg >= 0 && numg < games.Count) ? games[numg].PointsOne : 0;

            int p2 = (numg >= 0 && numg < games.Count) ? games[numg].PointsTwo : 0;

            bool isMyTurn = (numg >= 0 && numg < games.Count)

                ? (flag ? (games[numg].HandStarter == 1) : (games[numg].HandStarter == 2))

                : flag;

            GameMessage sentence = new GameMessage();

            sentence.game = id;

            sentence.order = 81;

            sentence.content = MaskInitHand1vs1(PZero, flag) + "-" + (isMyTurn ? "1" : "0") + $"-{p1}-{p2}";

            await Clients.Client(Context.ConnectionId).SendAsync("SetInitHand", sentence);



            if (numg >= 0 && numg < games.Count && games[numg].IsBotMatch && flag && !isMyTurn)

            {

                _ = Task.Run(async () =>

                {

                    await Task.Delay(Random.Shared.Next(2200, 3400));

                    await ExecuteBotMove1vs1(id);

                });

            }

        }



        private int FindGame1vs1(string player, bool position)

        {

            int result = -1;

            int contador = -1;

            foreach(GamePlayOneVsOne game in games)

            {

                contador++;

                if (position && game.IsActive)

                {

                    if (game.IdPOne == player)

                    {

                        result = contador;

                        break;

                    }

                } else

                {

                    if (game.IdPTwo == player)

                    {

                        result = contador;

                        break;

                    }

                }

            }

            return result;

        }



        private static int FindGame1vs1(int index)

        {

            int result = -1;

            int contador = -1;

            foreach (GamePlayOneVsOne game in games)

            {

                contador++;

                if (game.Id == index)

                {

                   result = contador;

                   break;

                }

            }

            return result;

        }



        private string FindInitHand(int id)

        {

            string mano = "";

            foreach (GamePlayOneVsOne game in games)

            {

                if (game.Id == id)

                {

                    mano = game.InitHand;

                    break;

                }

            }

            return mano;

        }



        private static string MaskInitHand1vs1(string fullHand, bool isPlayerOne)

        {

            if (string.IsNullOrWhiteSpace(fullHand)) return fullHand;

            var parts = fullHand.Split('-');

            if (parts.Length < 7) return fullHand;



            // En 1vs1 el formato estándar de InitHand es:

            // parts[0], parts[1], parts[2] = 3 cartas del Jugador 1

            // parts[3], parts[4], parts[5] = 3 cartas del Jugador 2

            // parts[6] = Carta de La Vida (triunfo visible para ambos)

            // Masking anti-trampas: el oponente ve 99 para cartas que no le pertenecen

            if (isPlayerOne)

            {

                return $"{parts[0]}-{parts[1]}-{parts[2]}-99-99-99-{parts[6]}";

            }

            else

            {

                return $"99-99-99-{parts[3]}-{parts[4]}-{parts[5]}-{parts[6]}";

            }

        }



        public async Task RequestCard1vs1(GameMessage move)

        {

            try

            {

                GameLogger.Log(move.game, "RequestCard1vs1", $"Order:{move.order}, Cliente:{Context.ConnectionId}, Move:{move.content}");

                int numg = FindGame1vs1(move.game);

                if (numg < 0 || numg >= games.Count)

                {

                    Console.WriteLine($"[RequestCard1vs1] El juego {move.game} no existe en memoria. Notificando GameAlreadyFinished a {Context.ConnectionId}");

                    await Clients.Caller.SendAsync("GameAlreadyFinished", new

                    {

                        gameId = move.game,

                        message = "La partida ya ha concluido.",

                        redirectTo = "/desk"

                    });

                    return;

                }



                var targetGame = games[numg];

                if (targetGame.HasPaidOut || targetGame.IsFinished || !targetGame.IsActive)

                {

                    Console.WriteLine($"[RequestCard1vs1] RECHAZADO: El juego {move.game} ya fue liquidado o finalizado. Notificando GameAlreadyFinished a {Context.ConnectionId}");

                    await Clients.Caller.SendAsync("GameAlreadyFinished", new

                    {

                        gameId = move.game,

                        message = "Esta partida ya ha concluido y fue liquidada.",

                        redirectTo = "/desk"

                    });

                    return;

                }



                string[] daticos = move.content.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                bool isPlayerOne = (Context.ConnectionId == games[numg].IdPOne);

                bool isPlayerTwo = (Context.ConnectionId == games[numg].IdPTwo);



            if (!isPlayerOne && !isPlayerTwo)

            {

                // Auto-reparación resiliente de socket reconectado:

                // Estrategia A: Identificar por el socket del rival en el mensaje

                string oppSocket = "";

                if (move.order == 82 && daticos.Length > 1) oppSocket = daticos[1];

                else if (move.order == 83 && daticos.Length > 0) oppSocket = daticos[0];



                if (!string.IsNullOrEmpty(oppSocket))

                {

                    if (oppSocket == games[numg].IdPTwo)

                    {

                        games[numg].IdPOne = Context.ConnectionId;

                        isPlayerOne = true;

                        isPlayerTwo = false;

                        Console.WriteLine($"[RequestCard1vs1] Auto-reparado P1 (rival es P2). Nuevo IdPOne: {Context.ConnectionId}");

                    }

                    else if (oppSocket == games[numg].IdPOne)

                    {

                        games[numg].IdPTwo = Context.ConnectionId;

                        isPlayerOne = false;

                        isPlayerTwo = true;

                        Console.WriteLine($"[RequestCard1vs1] Auto-reparado P2 (rival es P1). Nuevo IdPTwo: {Context.ConnectionId}");

                    }

                }



                // Estrategia B: Identificar por nombre de usuario del jugador conectado

                if (!isPlayerOne && !isPlayerTwo)

                {

                    var callerPlayer = SearchPlayer(Context.ConnectionId);

                    if (callerPlayer != null && !string.IsNullOrEmpty(callerPlayer.Name) && callerPlayer.Name != "nulo")

                    {

                        if (callerPlayer.Name.Equals(games[numg].NamePOne, StringComparison.OrdinalIgnoreCase))

                        {

                            games[numg].IdPOne = Context.ConnectionId;

                            isPlayerOne = true;

                            isPlayerTwo = false;

                            Console.WriteLine($"[RequestCard1vs1] Auto-reparado P1 por nombre de usuario ({callerPlayer.Name}).");

                        }

                        else if (callerPlayer.Name.Equals(games[numg].NamePTwo, StringComparison.OrdinalIgnoreCase))

                        {

                            games[numg].IdPTwo = Context.ConnectionId;

                            isPlayerOne = false;

                            isPlayerTwo = true;

                            Console.WriteLine($"[RequestCard1vs1] Auto-reparado P2 por nombre de usuario ({callerPlayer.Name}).");

                        }

                    }

                }



                // Estrategia C: Deducción por turno de juego

                if (!isPlayerOne && !isPlayerTwo)

                {

                    if (move.order == 82)

                    {

                        isPlayerOne = games[numg].PlayerTurn;

                        isPlayerTwo = !games[numg].PlayerTurn;

                    }

                    else

                    {

                        isPlayerOne = !games[numg].PlayerTurn;

                        isPlayerTwo = games[numg].PlayerTurn;

                    }



                    if (isPlayerOne) games[numg].IdPOne = Context.ConnectionId;

                    else games[numg].IdPTwo = Context.ConnectionId;



                    Console.WriteLine($"[RequestCard1vs1] Auto-reparado por turno de juego. EsP1={isPlayerOne}, EsP2={isPlayerTwo}");

                }

            }



            // Asegurar que el socket activo esté vinculado al grupo de la sala 1vs1

            await Groups.AddToGroupAsync(Context.ConnectionId, $"game1vs1_{move.game}");



            if (isPlayerOne)

            {

                games[numg].IdPOne = Context.ConnectionId;

                games[numg].P1DisconnectedAt = null;

            }

            else

            {

                games[numg].IdPTwo = Context.ConnectionId;

                games[numg].P2DisconnectedAt = null;

            }



            string targetOpp = isPlayerOne ? games[numg].IdPTwo : games[numg].IdPOne;

            GameMessage sentence = new GameMessage();



            // DETERMINACIÓN AUTORITATIVA DEL SERVIDOR:

            // Si CurrentLeadMove == null, la mesa está vacía: la jugada actual ES 100% de Salida (Lead / Mano).

            // Si CurrentLeadMove != null, hay una carta en mesa: la jugada actual ES 100% de Respuesta (Response / Pie).

            bool isLeadPlay = (games[numg].CurrentLeadMove == null);



            if (isLeadPlay)

            {

                // 1. JUEGO DEL QUE LLEVA LA MANO (Salida)

                int leadCardId = -1;

                if (move.order == 82 && daticos.Length > 2 && int.TryParse(daticos[2], out int p1))

                {

                    leadCardId = p1;

                }

                else if (move.order == 83 && daticos.Length > 3 && int.TryParse(daticos[3], out int p2))

                {

                    leadCardId = p2;

                }

                else if (daticos.Length > 2 && int.TryParse(daticos[2], out int p3))

                {

                    leadCardId = p3;

                }

                else if (daticos.Length > 1 && int.TryParse(daticos[1], out int p4))

                {

                    leadCardId = p4;

                }

                if (leadCardId < 0) leadCardId = 0;

                // Blindaje de posesión de carta: verificar que la carta jugada exista realmente en la mano del jugador
                var activeLeadHand = isPlayerOne ? games[numg].CardsOne : games[numg].CardsTwo;
                if (activeLeadHand != null && activeLeadHand.Count > 0 && !activeLeadHand.Any(c => c.Id == leadCardId))
                {
                    Console.WriteLine($"[SECURITY] Jugador {(isPlayerOne ? 1 : 2)} intentó jugar carta {leadCardId} que NO posee en su mano. Forzando carta legítima {activeLeadHand[0].Id}.");
                    leadCardId = activeLeadHand[0].Id;
                }

                sentence.game = move.game;

                sentence.order = 84;

                sentence.content = $"{Context.ConnectionId} {targetOpp} {leadCardId} 0";

                games[numg].CurrentLeadMove = sentence;

                games[numg].LeadPlayer = isPlayerOne ? 1 : 2;

                games[numg].PlayerTurn = !isPlayerOne; // Pasa el turno al contrincante que responde

                games[numg].LastTurnActionAt = DateTime.UtcNow;



                if (isPlayerOne) games[numg].CardsOne.RemoveAll(c => c.Id == leadCardId);

                else games[numg].CardsTwo.RemoveAll(c => c.Id == leadCardId);



                Console.WriteLine($"[RequestCard1vs1 LEAD] Jugador {(isPlayerOne ? 1 : 2)} lanzó carta {leadCardId}. Enviando 84 a rival ({targetOpp})");



                if (!string.IsNullOrEmpty(targetOpp))

                {

                    await Clients.Client(targetOpp).SendAsync("ResponseCard1vs1", sentence);

                }

                await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("ResponseCard1vs1", sentence);



                if (games[numg].IsBotMatch && games[numg].PlayerTurn == false)

                {

                    _ = Task.Run(async () =>

                    {

                        await Task.Delay(Random.Shared.Next(1800, 3000));

                        await ExecuteBotMove1vs1(move.game);

                    });

                }

            }

            else

            {

                // 2. JUEGO DEL QUE RESPONDE A LA CARTA EN MESA (Pie)

                int incomingPlayer = isPlayerOne ? 1 : 2;

                if (games[numg].LeadPlayer == incomingPlayer)

                {

                    Console.WriteLine($"[RequestCard1vs1] Descartando jugada duplicada del jugador líder ({Context.ConnectionId})");

                    await SyncTable1vs1(move.game);

                    return;

                }



                int cardone = -1;

                if (games[numg].CurrentLeadMove != null && !string.IsNullOrEmpty(games[numg].CurrentLeadMove.content))

                {

                    var leadParts = games[numg].CurrentLeadMove.content.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                    if (leadParts.Length > 2 && int.TryParse(leadParts[2], out int parsedLead))

                    {

                        cardone = parsedLead;

                    }

                }

                if (cardone < 0 && daticos.Length > 1 && int.TryParse(daticos[1], out int parsedC1Fallback))

                {

                    cardone = parsedC1Fallback;

                }

                if (cardone < 0) cardone = 0;



                int cardtwo = -1;

                if (move.order == 83 && daticos.Length > 3 && int.TryParse(daticos[3], out int parsedResp83))

                {

                    cardtwo = parsedResp83;

                }

                else if (move.order == 82 && daticos.Length > 2 && int.TryParse(daticos[2], out int parsedResp82))

                {

                    cardtwo = parsedResp82;

                }

                else if (daticos.Length > 1 && int.TryParse(daticos[1], out int parsedC2Fallback))

                {

                    cardtwo = parsedC2Fallback;

                }

                if (cardtwo < 0) cardtwo = 0;



                int cardzero = games[numg].Life?.Id ?? 0;
                if (cardzero <= 0 && daticos.Length > 4 && int.TryParse(daticos[4], out int parsedLife))
                {
                    cardzero = parsedLife;
                }



                string rone = games[numg].RoundOne.ToString();

                string rtwo = games[numg].RoundTwo.ToString();

                string pone = games[numg].PointsOne.ToString();

                string ptwo = games[numg].PointsTwo.ToString();

                string mdef = "";

                string rdef = "";

                int leadCard = cardone;

                int respCard = cardtwo;



                bool leadIsPlayerOne = (games[numg].LeadPlayer == 1);

                // Blindaje de posesión de carta del jugador que responde (Pie)
                var activeRespHand = leadIsPlayerOne ? games[numg].CardsTwo : games[numg].CardsOne;
                if (activeRespHand != null && activeRespHand.Count > 0 && !activeRespHand.Any(c => c.Id == respCard))
                {
                    Console.WriteLine($"[SECURITY] Jugador respondedor intentó jugar carta {respCard} que NO posee en su mano. Forzando carta legítima {activeRespHand[0].Id}.");
                    respCard = activeRespHand[0].Id;
                    cardtwo = respCard;
                }

                if (leadIsPlayerOne) games[numg].CardsTwo.RemoveAll(c => c.Id == respCard);

                else games[numg].CardsOne.RemoveAll(c => c.Id == respCard);

                // Asegurar que la carta líder también quede descontada

                if (leadIsPlayerOne) games[numg].CardsOne.RemoveAll(c => c.Id == leadCard);

                else games[numg].CardsTwo.RemoveAll(c => c.Id == leadCard);



                // Capturar el estado de Tumba al inicio de la baza:

                bool wasInTumbaOne = games[numg].IsTumbaOne;

                bool wasInTumbaTwo = games[numg].IsTumbaTwo;



                bool isTumbaMulti = wasInTumbaOne || wasInTumbaTwo ||

                                   games[numg].PointsOne >= 9 || games[numg].PointsTwo >= 9 ||

                                   (games[numg].IsTumbaDeParaAtrasOne && games[numg].PointsOne == 8) ||

                                   (games[numg].IsTumbaDeParaAtrasTwo && games[numg].PointsTwo == 8);



                bool isCogida = false;

                int cogidaWinner = 0; // 1 = playerOne, 2 = playerTwo

                if (!isTumbaMulti && ((leadCard == 7 && respCard == 0) || (leadCard == 0 && respCard == 7)))

                {

                    isCogida = true;

                    if (leadCard == 0)

                    {

                        cogidaWinner = leadIsPlayerOne ? 1 : 2;

                    }

                    else

                    {

                        cogidaWinner = leadIsPlayerOne ? 2 : 1;

                    }

                }



                if (isCogida)

                {

                    if (cogidaWinner == 1) games[numg].PointsOne += 3;

                    else games[numg].PointsTwo += 3;

                    Console.WriteLine($"[La Cogia] ¡Jugador {cogidaWinner} se acredita +3 piedras! (Puntos actuales: P1={games[numg].PointsOne}, P2={games[numg].PointsTwo})");

                }



                // DetermineGame1vs1 retorna "1" si la carta de salida (lead) gana, o "0" si la de respuesta gana

                string cardwin = GamePlayOneVsOne.DetermineGame1vs1(cardone, cardtwo, cardzero, true);

                mdef = cardwin;



                bool trickWinnerIsPlayerOne = (cardwin == "1") ? leadIsPlayerOne : !leadIsPlayerOne;



                // Sincronizar autoritativamente el turno para la siguiente baza:

                games[numg].PlayerTurn = trickWinnerIsPlayerOne;

                games[numg].LastTurnActionAt = DateTime.UtcNow;



                int stake = games[numg].CurrentStake > 0 ? games[numg].CurrentStake : 1;

                bool deferP1Payout = false;
                bool deferP2Payout = false;

                if (trickWinnerIsPlayerOne)

                {

                    games[numg].RoundOne++; 

                    rone = games[numg].RoundOne.ToString();

                    if (games[numg].RoundOne == 2)

                    {

                        games[numg].IsHandTransitioning = true;

                        mdef = leadIsPlayerOne ? "3" : "2"; 

                        games[numg].RoundOne = 0; 

                        games[numg].RoundTwo = 0;



                        // Reglas oficiales de Tumba y Obligado (basadas en el estado al comenzar la mano):

                        bool isP1Winner = false;

                        if (wasInTumbaOne && wasInTumbaTwo)

                        {

                            // En Obligado: Quien gane 2 de 3 bazas gana el juego

                            mdef = leadIsPlayerOne ? "5" : "4";

                            isP1Winner = true;

                        }

                        else if (wasInTumbaOne)

                        {

                            // Jugador 1 estaba en Tumba y ganó la mano -> Gana la partida (Tumba completada)

                            mdef = leadIsPlayerOne ? "5" : "4";

                            isP1Winner = true;

                        }

                        else if (wasInTumbaTwo)

                        {

                            // Jugador 2 estaba en Tumba y perdió la mano -> Cae en Tumba (-3 pts para él, +3 para J1)

                            int oldP1 = games[numg].PointsOne;

                            int oldP2 = games[numg].PointsTwo;

                            games[numg].PointsTwo = Math.Max(0, games[numg].PointsTwo - 3);

                            games[numg].PointsOne += 3;

                            games[numg].UpdateTumbaStatus(oldP1, oldP2);

                        }

                        else

                        {

                            // Ninguno en Tumba: se suma el valor de la apuesta (stake).

                            // Si llega a >= 9, ENTRA en Tumba para la siguiente mano, pero NO gana la partida aún.

                            int oldP1 = games[numg].PointsOne;

                            int oldP2 = games[numg].PointsTwo;

                            games[numg].PointsOne += stake;

                            games[numg].UpdateTumbaStatus(oldP1, oldP2);

                        }



                        if (isP1Winner)
                        {
                            deferP1Payout = true;
                        }



                        pone = games[numg].PointsOne.ToString();

                        ptwo = games[numg].PointsTwo.ToString();

                    }

                }

                else

                {

                    games[numg].RoundTwo++;

                    rtwo = games[numg].RoundTwo.ToString();

                    if (games[numg].RoundTwo == 2)

                    {

                        games[numg].IsHandTransitioning = true;

                        mdef = (!leadIsPlayerOne) ? "3" : "2"; 

                        games[numg].RoundOne = 0; 

                        games[numg].RoundTwo = 0;



                        bool isP2Winner = false;

                        if (wasInTumbaOne && wasInTumbaTwo)

                        {

                            // En Obligado: Quien gane 2 de 3 bazas gana el juego

                            mdef = (!leadIsPlayerOne) ? "5" : "4";

                            isP2Winner = true;

                        }

                        else if (wasInTumbaTwo)

                        {

                            // Jugador 2 estaba en Tumba y ganó la mano -> Gana la partida (Tumba completada)

                            mdef = (!leadIsPlayerOne) ? "5" : "4";

                            isP2Winner = true;

                        }

                        else if (wasInTumbaOne)

                        {

                            // Jugador 1 estaba en Tumba y perdió la mano -> Cae en Tumba (-3 pts para él, +3 para J2)

                            int oldP1 = games[numg].PointsOne;

                            int oldP2 = games[numg].PointsTwo;

                            games[numg].PointsOne = Math.Max(0, games[numg].PointsOne - 3);

                            games[numg].PointsTwo += 3;

                            games[numg].UpdateTumbaStatus(oldP1, oldP2);

                        }

                        else

                        {

                            // Ninguno en Tumba: se suma el valor de la apuesta (stake).

                            // Si llega a >= 9, ENTRA en Tumba para la siguiente mano, pero NO gana la partida aún.

                            int oldP1 = games[numg].PointsOne;

                            int oldP2 = games[numg].PointsTwo;

                            games[numg].PointsTwo += stake;

                            games[numg].UpdateTumbaStatus(oldP1, oldP2);

                        }



                        if (isP2Winner)

                        {

                            if (games[numg].IsBotMatch)

                            {

                                _ = TriggerBotTaunt(games[numg], "perrera", "¡Ta' barata la perrera!", "🐕", 600);

                            }

                            deferP2Payout = true;

                        }

                        else if (games[numg].IsBotMatch)

                        {

                            double r = Random.Shared.NextDouble();

                            if (r < 0.40) _ = TriggerBotTaunt(games[numg], "te_tumbe", "¡Te tumbé, papá!", "🪓", 600);

                            else if (r < 0.70) _ = TriggerBotTaunt(games[numg], "mantequilla", "¡Qué mantequilla!", "🧈", 600);

                        }



                        pone = games[numg].PointsOne.ToString();

                        ptwo = games[numg].PointsTwo.ToString();

                    }

                    else if (games[numg].IsBotMatch && games[numg].RoundTwo == 1 && games[numg].RoundOne == 0)

                    {

                        if (Random.Shared.NextDouble() < 0.30)

                        {

                            _ = TriggerBotTaunt(games[numg], "te_tumbe", "¡La primera es mía!", "🪓", 600);

                        }

                    }

                }

                pone = games[numg].PointsOne.ToString();

                ptwo = games[numg].PointsTwo.ToString();

                sentence.game = move.game;

                sentence.order = 85;

                sentence.content = cardone + " " + cardtwo + " " + cardzero + " ";

                rdef = cardwin + " " + mdef + " " + rone + " " + rtwo + " " + pone + " " + ptwo;

                sentence.content += rdef;

                games[numg].CurrentLeadMove = null;

                games[numg].LeadPlayer = 0;

                Console.WriteLine($"[RequestCard1vs1 85/RESP] Enviando a rival ({targetOpp}): 85 {sentence.content}");

                if (!string.IsNullOrEmpty(targetOpp))
                {
                    await Clients.Client(targetOpp).SendAsync("ResponseCard1vs1", sentence);
                }
                await Clients.OthersInGroup($"game1vs1_{move.game}").SendAsync("ResponseCard1vs1", sentence);

                await Clients.Client(Context.ConnectionId).SendAsync("ReasonRound1vs1", rdef);

                // Liquidar DESPUÉS de enviar la carta de respuesta para que ambos jugadores vean la carta decisiva (Tumba)
                if (deferP1Payout)
                {
                    await ProcessMatchPayout(numg, games[numg].IdPOne, games[numg].IdPTwo, "VictoriaPorPuntos");
                }
                else if (deferP2Payout)
                {
                    await ProcessMatchPayout(numg, games[numg].IdPTwo, games[numg].IdPOne, "VictoriaPorPuntos");
                }



                if (!games[numg].IsFinished && games[numg].RoundOne == 0 && games[numg].RoundTwo == 0)

                {

                    int gId = move.game;

                    _ = Task.Run(async () =>

                    {

                        await Task.Delay(5500);

                        int idx = FindGame1vs1(gId);

                        if (idx >= 0 && idx < games.Count && !games[idx].IsFinished && games[idx].IsActive && games[idx].RoundOne == 0 && games[idx].RoundTwo == 0)

                        {

                            await ChangeGame1vs1Core(gId);

                        }

                    });

                }

                else if (games[numg].IsBotMatch && !games[numg].IsFinished && games[numg].PlayerTurn == false && games[numg].RoundOne < 2 && games[numg].RoundTwo < 2)

                {

                    _ = Task.Run(async () =>

                    {

                        // Espera a que termine la animación de limpieza del cliente (2.2s + 0.85s = ~3.05s)

                        await Task.Delay(Random.Shared.Next(3800, 4400));

                        await ExecuteBotMove1vs1(move.game);

                    });

                }

            }

        }

        catch (Exception ex)

        {

            GameLogger.Log(move.game, "RequestCard1vs1_Exception", $"Error en RequestCard1vs1 orden {move.order}: {ex.Message}");

            Console.WriteLine($"[RequestCard1vs1 EXCEPTION] {ex.Message}\n{ex.StackTrace}");

        }

    }



        public async Task TimeoutRound1vs1(GameMessage move)

        {

            GameLogger.Log(move.game, "TimeoutRound1vs1", $"Cliente: {Context.ConnectionId}");

            int numg = FindGame1vs1(move.game);

            if (numg < 0 || numg >= games.Count || games[numg].HasPaidOut || games[numg].IsFinished || !games[numg].IsActive)

            {

                await Clients.Caller.SendAsync("GameAlreadyFinished", new

                {

                    gameId = move.game,

                    message = "La partida ya ha concluido y fue liquidada.",

                    redirectTo = "/desk"

                });

                return;

            }



            string caller = Context.ConnectionId;

            bool callerIsP1 = (caller == games[numg].IdPOne);

            string winnerId = callerIsP1 ? games[numg].IdPTwo : games[numg].IdPOne;

            string loserId = caller;



            int stake = games[numg].CurrentStake > 0 ? games[numg].CurrentStake : 1;

            bool wasInTumbaOne = games[numg].IsTumbaOne;

            bool wasInTumbaTwo = games[numg].IsTumbaTwo;

            bool isGameOver = false;

            games[numg].LastTurnActionAt = DateTime.UtcNow;



            if (callerIsP1)

            {

                // P1 agotó el tiempo -> P2 gana la ronda

                if (wasInTumbaTwo)

                {

                    // P2 estaba en Tumba y gana la partida

                    isGameOver = true;

                }

                else if (wasInTumbaOne)

                {

                    // P1 estaba en Tumba y agotó el tiempo -> cae en Tumba (-3 pts)

                    int oldP1 = games[numg].PointsOne;

                    int oldP2 = games[numg].PointsTwo;

                    games[numg].PointsOne = Math.Max(0, games[numg].PointsOne - 3);

                    games[numg].PointsTwo += 3;

                    games[numg].UpdateTumbaStatus(oldP1, oldP2);

                }

                else

                {

                    int oldP1 = games[numg].PointsOne;

                    int oldP2 = games[numg].PointsTwo;

                    games[numg].PointsTwo += stake;

                    games[numg].UpdateTumbaStatus(oldP1, oldP2);

                }

            }

            else

            {

                // P2 agotó el tiempo -> P1 gana la ronda

                if (wasInTumbaOne)

                {

                    // P1 estaba en Tumba y gana la partida

                    isGameOver = true;

                }

                else if (wasInTumbaTwo)

                {

                    // P2 estaba en Tumba y agotó el tiempo -> cae en Tumba (-3 pts)

                    int oldP1 = games[numg].PointsOne;

                    int oldP2 = games[numg].PointsTwo;

                    games[numg].PointsTwo = Math.Max(0, games[numg].PointsTwo - 3);

                    games[numg].PointsOne += 3;

                    games[numg].UpdateTumbaStatus(oldP1, oldP2);

                }

                else

                {

                    int oldP1 = games[numg].PointsOne;

                    int oldP2 = games[numg].PointsTwo;

                    games[numg].PointsOne += stake;

                    games[numg].UpdateTumbaStatus(oldP1, oldP2);

                }

            }



            games[numg].RoundOne = 0;

            games[numg].RoundTwo = 0;



            string p1Score = games[numg].PointsOne.ToString();

            string p2Score = games[numg].PointsTwo.ToString();



            if (isGameOver)

            {

                await ProcessMatchPayout(numg, winnerId, loserId, "TiempoAgotado");

            }

            else

            {

                // AUTORIDAD TOTAL EN SERVIDOR: Garantizar que se reparta la siguiente mano

                // sin depender exclusivamente del navegador del jugador ganador.

                int gId = move.game;

                _ = Task.Run(async () =>

                {

                    await Task.Delay(4500);

                    int idx = FindGame1vs1(gId);

                    if (idx >= 0 && idx < games.Count && !games[idx].IsFinished && games[idx].IsActive && games[idx].RoundOne == 0 && games[idx].RoundTwo == 0)

                    {

                        await ChangeGame1vs1Core(gId);

                    }

                });

            }



            // Notificar a ambos clientes

            await Clients.Client(winnerId).SendAsync("RoundTimeoutNotice", new

            {

                won = true,

                gameOver = isGameOver,

                pointsOne = p1Score,

                pointsTwo = p2Score,

                message = "⏳ ¡El contrincante agotó sus 30 segundos! Ganaste la ronda."

            });



            await Clients.Client(loserId).SendAsync("RoundTimeoutNotice", new

            {

                won = false,

                gameOver = isGameOver,

                pointsOne = p1Score,

                pointsTwo = p2Score,

                message = "⏳ Se agotaron tus 30 segundos para jugar. Perdiste la ronda."

            });

        }



        public async Task SurrenderGame1vs1(GameMessage move)

        {

            Console.WriteLine($"[SurrenderGame1vs1] Cliente: {Context.ConnectionId}, Juego: {move.game}");

            int numg = FindGame1vs1(move.game);

            if (numg < 0 || numg >= games.Count || games[numg].HasPaidOut || games[numg].IsFinished || !games[numg].IsActive)

            {

                await Clients.Caller.SendAsync("GameAlreadyFinished", new

                {

                    gameId = move.game,

                    message = "La partida ya ha concluido y fue liquidada.",

                    redirectTo = "/desk"

                });

                return;

            }



            string caller = Context.ConnectionId;

            bool callerIsP1 = (caller == games[numg].IdPOne);

            string winnerId = callerIsP1 ? games[numg].IdPTwo : games[numg].IdPOne;

            string loserId = caller;



            // Procesar liquidación de monedas (80% ganador, 20% administrador)

            await ProcessMatchPayout(numg, winnerId, loserId, "Rendicion");



            // Notificar al ganador que el oponente se rindió
            await Clients.Client(winnerId).SendAsync("OpponentSurrendered", new
            {
                winnerId = winnerId,
                loserId = loserId,
                message = "🏆 ¡Tu contrincante ha abandonado la partida! Has ganado automáticamente el premio."
            });

            // Notificar ÚNICAMENTE al jugador que se rindió (JAMAŚ al grupo completo, para no mostrar derrota al ganador)
            if (!string.IsNullOrEmpty(loserId))
            {
                await Clients.Client(loserId).SendAsync("YouSurrendered", new
                {
                    winnerId = winnerId,
                    loserId = loserId,
                    message = "Has abandonado la partida. Tu contrincante fue declarado ganador."
                });
            }

        }



        /// <summary>

        /// El jugador activo reclama la victoria porque el rival agotó sus 30 segundos de turno o se desconectó.

        /// </summary>

        public async Task ClaimOpponentTimeout1vs1(int gameId)

        {

            Console.WriteLine($"[ClaimOpponentTimeout1vs1] Cliente: {Context.ConnectionId}, Juego: {gameId}");

            int numg = FindGame1vs1(gameId);

            if (numg < 0 || numg >= games.Count)

            {

                await Clients.Caller.SendAsync("ClaimRejected", new { message = "La partida no existe o ya ha concluido." });

                return;

            }

            var game = games[numg];

            if (!game.IsActive || game.HasPaidOut || game.IsFinished)

            {

                Console.WriteLine($"[ClaimOpponentTimeout1vs1] RECHAZADO para {Context.ConnectionId}: El juego {gameId} ya ha finalizado o fue pagado.");

                await Clients.Caller.SendAsync("ClaimRejected", new { message = "Esta partida ya ha concluido y no admite más reclamos." });

                return;

            }



            string caller = Context.ConnectionId;

            bool callerIsP1 = (caller == game.IdPOne);

            bool callerIsP2 = (caller == game.IdPTwo);

            if (!callerIsP1 && !callerIsP2) return;



            // Blindaje defensivo en backend: No permitir reclamos durante Tumba ni en transición de manos sin cartas

            if (game.IsTumbaOne || game.IsTumbaTwo)

            {

                Console.WriteLine($"[ClaimOpponentTimeout1vs1] RECHAZADO para {caller}: El juego {gameId} se encuentra en fase de Tumba.");

                return;

            }



            if ((game.CardsOne == null || game.CardsOne.Count == 0) && (game.CardsTwo == null || game.CardsTwo.Count == 0))

            {

                Console.WriteLine($"[ClaimOpponentTimeout1vs1] RECHAZADO para {caller}: El juego {gameId} está en transición de reparto de manos.");

                return;

            }



            DateTime? rivalDisconnectedAt = callerIsP1 ? game.P2DisconnectedAt : game.P1DisconnectedAt;

            bool isCallerTurn = callerIsP1 ? game.PlayerTurn : !game.PlayerTurn;



            // BLINDAJE CRÍTICO DE TURNO: Si el rival NO está desconectado y el reclamo es por inactividad de turno,

            // NUNCA permitir que el jugador cuyo turno está activo reclame victoria!

            if (!rivalDisconnectedAt.HasValue && isCallerTurn)

            {

                Console.WriteLine($"[ClaimOpponentTimeout1vs1] RECHAZADO para {caller}: Reclamo inválido en turno propio.");

                await Clients.Caller.SendAsync("ClaimRejected", new { 

                    message = "No puedes reclamar victoria en tu propio turno de juego. Te corresponde lanzar una carta." 

                });

                return;

            }



            // Blindaje temporal estricto: Validación del período de gracia de 60 segundos (1 minuto)

            if (rivalDisconnectedAt.HasValue)

            {

                var elapsedDisconnect = (DateTime.UtcNow - rivalDisconnectedAt.Value).TotalSeconds;

                if (elapsedDisconnect < 58) // Tolerancia de 2s para latencia de red (60 segundos totales)

                {

                    int remain = Math.Max(1, 60 - (int)elapsedDisconnect);

                    Console.WriteLine($"[ClaimOpponentTimeout1vs1] RECHAZADO para {caller}: Período de gracia de 1 minuto activo ({remain}s restantes).");

                    await Clients.Caller.SendAsync("ClaimRejected", new { 

                        message = $"Tu rival perdió internet hace poco. Dispone de {remain} segundos de cortesía (1 minuto total) para reconectarse." 

                    });

                    return;

                }

            }

            else

            {

                // Inactividad durante el turno regular:

                var elapsedInactivity = (DateTime.UtcNow - game.LastTurnActionAt).TotalSeconds;

                if (game.IsBotMatch)

                {

                    // En partidas contra Bot virtual, no aplica período de gracia por microcorte/red.

                    // Si el bot no jugó dentro del tiempo de turno normal (28s), se adjudica la victoria de inmediato.

                    if (elapsedInactivity < 28)

                    {

                        Console.WriteLine($"[ClaimOpponentTimeout1vs1] RECHAZADO contra Bot: Turno de bot aún en progreso ({elapsedInactivity:F1}s).");

                        return;

                    }

                }

                else

                {

                    // En partidas contra humanos, debe haber transcurrido al menos 50s desde la última acción de turno

                    if (elapsedInactivity < 50)

                    {

                        int remain = Math.Max(1, 55 - (int)elapsedInactivity);

                        Console.WriteLine($"[ClaimOpponentTimeout1vs1] RECHAZADO para {caller}: Turno y gracia activos ({remain}s restantes).");

                        await Clients.Caller.SendAsync("ClaimRejected", new { 

                            message = $"Tu contrincante aún tiene tiempo de juego y gracia activo ({remain}s restantes)." 

                        });

                        return;

                    }

                }

            }



            string winnerId = caller;

            string loserId = callerIsP1 ? game.IdPTwo : game.IdPOne;



            // Procesar liquidación otorgando la victoria al jugador activo

            await ProcessMatchPayout(numg, winnerId, loserId, "AbandonoRival");



            await Clients.Client(winnerId).SendAsync("OpponentSurrendered", new
            {
                winnerId = winnerId,
                loserId = loserId,
                message = "🏆 ¡Tu contrincante no respondió a tiempo y abandonó la partida! Has ganado la partida."
            });

            // Notificar ÚNICAMENTE al perdedor (JAMAŚ al grupo completo, para no mostrar derrota al ganador)
            if (!string.IsNullOrEmpty(loserId))
            {
                await Clients.Client(loserId).SendAsync("YouSurrendered", new
                {
                    winnerId = winnerId,
                    loserId = loserId,
                    message = "Partida perdida por tiempo agotado o desconexión."
                });
            }

        }



        /// <summary>

        /// Liquida las apuestas de la partida 1 vs 1:

        /// - Descuenta la apuesta al perdedor.

        /// - Retiene el 20% de comisión para la casa/administrador.

        /// - Entrega el 80% del pozo total al ganador.

        /// - Registra la partida en MatchBetRecords para auditoría y reportes del administrador.

        /// - Notifica a ambos jugadores con su saldo actualizado.

        /// </summary>

        private async Task ProcessMatchPayout(int gameIndex, string winnerConnectionId, string loserConnectionId, string reason)

        {

            await ProcessMatchPayoutCore(gameIndex, winnerConnectionId, loserConnectionId, reason);

        }



        /// <summary>

        /// Liquida autoritativamente las apuestas de la partida 1 vs 1. Puede ser invocado tanto por SignalR como por el Scavenger en segundo plano.

        /// </summary>

        private static async Task ProcessMatchPayoutCore(int gameIndex, string winnerConnectionId, string loserConnectionId, string reason)

        {

            if (gameIndex < 0 || gameIndex >= games.Count) return;

            var game = games[gameIndex];

            if (!game.IsActive || game.HasPaidOut || game.IsFinished)

            {

                Console.WriteLine($"[ProcessMatchPayout] RECHAZADO: El juego {game.Id} ya fue liquidado o está inactivo.");

                return;

            }

            game.IsActive = false;

            game.HasPaidOut = true;

            game.IsFinished = true;

            game.FinishedAt = DateTime.UtcNow;



            // Limpieza inmediata de sala privada en memoria si aplica

            lock (rooms1v1Lock)

            {

                var keysToRemove = rooms1v1.Where(kv => kv.Value.GameId == game.Id).Select(kv => kv.Key).ToList();

                foreach (var k in keysToRemove)

                {

                    rooms1v1.Remove(k);

                }

            }



            bool isSala = game.IsFriendlyRoom 

                || (!string.IsNullOrEmpty(game.RoomName) && game.RoomName.StartsWith("sala-", StringComparison.OrdinalIgnoreCase));

            if (!isSala)

            {

                lock (rooms1v1Lock)

                {

                    isSala = rooms1v1.Values.Any(s => s.GameId == game.Id);

                }

            }



            bool isTournamentMatch = !string.IsNullOrEmpty(game.RoomName) && game.RoomName.StartsWith("sala-torneo-", StringComparison.OrdinalIgnoreCase);

            bool isTournamentFinal = false;

            int payoutTournamentId = 0;

            string payoutTournamentName = "";

            string payoutTournamentRound = "";

            int payoutTournamentBuyIn = 0;

            int payoutTournamentTotalPot = 0;

            int payoutTournamentCommission = 0;

            int payoutTournamentPrize = 0;

            bool payoutFinalReady = false;

            string payoutFinalRoomName = "";



            int bet = isTournamentMatch ? 0 : (isSala ? Math.Max(100, game.Coins) : (game.Coins > 0 ? game.Coins : 200));

            int totalPot = bet * 2;

            int houseCommission;

            int winnerPrize;



            if (isTournamentMatch)

            {

                // En partidas de torneo: Las tarifas de inscripción ya se pagaron al registrarse.

                houseCommission = 0;

                winnerPrize = 0;

            }

            else if (isSala)

            {

                // En salas privadas (amistosas): Todo el dinero recaudado de la tarifa de sala va para la casa (Administrador)

                houseCommission = totalPot;

                winnerPrize = 0;

            }

            else

            {

                // En duelos de emparejamiento público: 10% para la casa, 90% para el ganador

                houseCommission = (int)Math.Round(totalPot * 0.10);

                winnerPrize = totalPot - houseCommission;

            }



            int winnerNewCoins = 0;

            int loserNewCoins = 0;

            int winnerWins = 0;

            int winnerLosses = 0;

            string winnerLevel = "Peón de Casona";

            int loserWins = 0;

            int loserLosses = 0;

            string loserLevel = "Peón de Casona";



            string finalWinnerName = (winnerConnectionId == game.IdPOne) ? game.NamePOne : game.NamePTwo;

            string finalLoserName = (loserConnectionId == game.IdPOne) ? game.NamePOne : game.NamePTwo;

            int? finalWinnerDbId = null;

            int? finalLoserDbId = null;



            if (_staticScopeFactory != null)

            {

                try

                {

                    using (var scope = _staticScopeFactory.CreateScope())

                    {

                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();



                        // Blindaje de base de datos contra cobros duplicados (idempotencia absoluta)

                        bool alreadyPaidInDb = await db.MatchBetRecords.AnyAsync(m => m.GameId == game.Id);

                        if (alreadyPaidInDb)

                        {

                            Console.WriteLine($"[ProcessMatchPayout DB Guard] Ya existe registro en base de datos para GameId {game.Id}. Payout abortado para evitar duplicados.");

                            return;

                        }



                        var winnerPlayer = SearchPlayer(winnerConnectionId);

                        var loserPlayer = SearchPlayer(loserConnectionId);



                        string winnerName = !string.IsNullOrEmpty(winnerPlayer.Name) && winnerPlayer.Name != "nulo"

                            ? winnerPlayer.Name

                            : ((winnerConnectionId == game.IdPOne) ? game.NamePOne : game.NamePTwo);



                        string loserName = !string.IsNullOrEmpty(loserPlayer.Name) && loserPlayer.Name != "nulo"

                            ? loserPlayer.Name

                            : ((loserConnectionId == game.IdPOne) ? game.NamePOne : game.NamePTwo);



                        string winnerEmail = winnerPlayer.Email ?? "";

                        string loserEmail = loserPlayer.Email ?? "";



                        string winnerUserId = (winnerConnectionId == game.IdPOne) ? game.UserIdPOne : game.UserIdPTwo;

                        string loserUserId = (loserConnectionId == game.IdPOne) ? game.UserIdPOne : game.UserIdPTwo;



                        var dbWinner = db.Users.FirstOrDefault(u => 

                            (!string.IsNullOrEmpty(winnerUserId) && u.Id.ToString() == winnerUserId) ||

                            (!string.IsNullOrEmpty(winnerName) && u.Username.ToLower() == winnerName.ToLower()) || 

                            (!string.IsNullOrEmpty(winnerEmail) && u.Email.ToLower() == winnerEmail.ToLower()));



                        var dbLoser = db.Users.FirstOrDefault(u => 

                            (!string.IsNullOrEmpty(loserUserId) && u.Id.ToString() == loserUserId) ||

                            (!string.IsNullOrEmpty(loserName) && u.Username.ToLower() == loserName.ToLower()) || 

                            (!string.IsNullOrEmpty(loserEmail) && u.Email.ToLower() == loserEmail.ToLower()));



                        if (dbWinner != null)

                        {

                            finalWinnerName = dbWinner.Username;

                            finalWinnerDbId = dbWinner.Id;

                        }

                        else if (!string.IsNullOrEmpty(winnerName))

                        {

                            finalWinnerName = winnerName;

                        }



                        if (dbLoser != null)

                        {

                            finalLoserName = dbLoser.Username;

                            finalLoserDbId = dbLoser.Id;

                        }

                        else if (!string.IsNullOrEmpty(loserName))

                        {

                            finalLoserName = loserName;

                        }



                        if (isTournamentMatch)

                        {

                            // En partidas de torneo: NO se descuentan monedas (el buy-in se cobró al inscribirse)

                            if (dbLoser != null)

                            {

                                dbLoser.Losses += 1;

                                dbLoser.Level = dbLoser.GetCalculatedLevel();

                                loserNewCoins = dbLoser.Coins;

                                loserPlayer.Coins = loserNewCoins;

                                loserWins = dbLoser.Wins;

                                loserLosses = dbLoser.Losses;

                                loserLevel = dbLoser.Level;

                            }

                            else

                            {

                                loserNewCoins = loserPlayer.Coins;

                                loserWins = 0;

                                loserLosses = 1;

                            }



                            if (dbWinner != null)

                            {

                                dbWinner.Wins += 1;

                                if (!dbWinner.IsVirtualBot)

                                {

                                    var (vetStartUtc, vetEndUtc) = VenezuelaTime.GetTodayRangeUtc();

                                    if (dbWinner.LastDailyWinDate == null || dbWinner.LastDailyWinDate.Value < vetStartUtc || dbWinner.LastDailyWinDate.Value >= vetEndUtc)

                                    {

                                        dbWinner.DailyWins = 1;

                                        dbWinner.LastDailyWinDate = DateTime.UtcNow;

                                    }

                                    else

                                    {

                                        dbWinner.DailyWins += 1;

                                    }

                                }

                                dbWinner.Level = dbWinner.GetCalculatedLevel();

                                winnerNewCoins = dbWinner.Coins;

                                winnerPlayer.Coins = winnerNewCoins;

                                winnerWins = dbWinner.Wins;

                                winnerLosses = dbWinner.Losses;

                                winnerLevel = dbWinner.Level;

                            }

                            else

                            {

                                winnerNewCoins = winnerPlayer.Coins;

                                winnerWins = 1;

                                winnerLosses = 0;

                            }

                        }

                        else

                        {

                            int actualLoserTaken = bet;
                            if (dbLoser != null)

                            {

                                int loserDeduction = Math.Min(Math.Max(0, dbLoser.Coins), bet);
                                actualLoserTaken = loserDeduction;

                                dbLoser.Coins -= loserDeduction;

                                dbLoser.BonusCoins = Math.Max(0, dbLoser.BonusCoins - loserDeduction);

                                dbLoser.Losses += 1;

                                dbLoser.Level = dbLoser.GetCalculatedLevel();

                                loserNewCoins = dbLoser.Coins;

                                loserPlayer.Coins = loserNewCoins;

                                loserWins = dbLoser.Wins;

                                loserLosses = dbLoser.Losses;

                                loserLevel = dbLoser.Level;

                            }

                            else

                            {

                                loserPlayer.Coins = Math.Max(0, loserPlayer.Coins - bet);

                                loserNewCoins = loserPlayer.Coins;

                                loserWins = 0;

                                loserLosses = 1;

                            }



                            if (dbWinner != null)

                            {

                                if (isSala)

                                {

                                    // En sala, ambos jugadores pagan la tarifa de sala de entrada (10 monedas) para la casa

                                    int winnerDeduction = Math.Min(dbWinner.Coins, bet);

                                    dbWinner.Coins -= winnerDeduction;

                                }

                                else

                                {

                                    int rawNetWinnerGain = Math.Max(0, winnerPrize - bet);
                                    int netWinnerGain = (!game.IsBotMatch && dbLoser != null)
                                        ? Math.Min(rawNetWinnerGain, (int)Math.Round(actualLoserTaken * 0.80))
                                        : rawNetWinnerGain;

                                    dbWinner.Coins += netWinnerGain;



                                    // BLINDAJE ANTI-CHIP DUMPING & CONVERSIÓN DE BONOS FRAUDULENTOS:

                                    // Si el perdedor es un humano que NUNCA ha depositado dinero real (jugaba con monedas de cortesía/bienvenida),

                                    // O si la partida terminó por Rendición o AbandonoVoluntario rápido:

                                    // Las monedas ganadas NO pueden transformarse en saldo retirable libre.

                                    // Se acreditan a dbWinner.Coins para jugar en la mesa, pero también a dbWinner.BonusCoins para que no puedan ser retiradas en efectivo.

                                    bool isQuickSurrender = (reason == "Rendicion" || reason == "AbandonoVoluntario");

                                    bool loserHasDeposit = false;

                                    if (dbLoser != null && !game.IsBotMatch)

                                    {

                                        loserHasDeposit = await db.PaymentRecharges.AnyAsync(r => r.UserId == dbLoser.Id && r.Status == "APROBADO");

                                    }



                                    if (!game.IsBotMatch && (isQuickSurrender || !loserHasDeposit))

                                    {

                                        dbWinner.BonusCoins += netWinnerGain;

                                        Console.WriteLine($"[AntiChipDumping] Ganancia de {netWinnerGain} monedas para {dbWinner.Username} retenida como BonusCoins. Motivo: Surrender={isQuickSurrender}, RivalSinDeposito={!loserHasDeposit}");

                                    }

                                }



                                dbWinner.Wins += 1;

                                if (!dbWinner.IsVirtualBot)

                                {

                                    var (vetStartUtc, vetEndUtc) = VenezuelaTime.GetTodayRangeUtc();

                                    if (dbWinner.LastDailyWinDate == null || dbWinner.LastDailyWinDate.Value < vetStartUtc || dbWinner.LastDailyWinDate.Value >= vetEndUtc)

                                    {

                                        dbWinner.DailyWins = 1;

                                        dbWinner.LastDailyWinDate = DateTime.UtcNow;

                                    }

                                    else

                                    {

                                        dbWinner.DailyWins += 1;

                                    }

                                }

                                dbWinner.Level = dbWinner.GetCalculatedLevel();

                                winnerNewCoins = dbWinner.Coins;

                                winnerPlayer.Coins = winnerNewCoins;

                                winnerWins = dbWinner.Wins;

                                winnerLosses = dbWinner.Losses;

                                winnerLevel = dbWinner.Level;

                            }

                            else

                            {

                                if (isSala)

                                {

                                    winnerPlayer.Coins = Math.Max(0, winnerPlayer.Coins - bet);

                                }

                                else

                                {

                                    winnerPlayer.Coins = Math.Max(0, winnerPlayer.Coins + (winnerPrize - bet));

                                }

                                winnerNewCoins = winnerPlayer.Coins;

                                winnerWins = 1;

                                winnerLosses = 0;

                            }

                        }



                        if (dbWinner != null || dbLoser != null)

                        {

                            string p1NameFallback = !string.IsNullOrWhiteSpace(game.NamePOne) ? game.NamePOne : SearchPlayer(game.IdPOne).Name;

                            string p2NameFallback = !string.IsNullOrWhiteSpace(game.NamePTwo) ? game.NamePTwo : SearchPlayer(game.IdPTwo).Name;

                            string winUser = dbWinner?.Username ?? (!string.IsNullOrWhiteSpace(winnerName) ? winnerName : (!string.IsNullOrWhiteSpace(finalWinnerName) ? finalWinnerName : "Desconocido"));

                            string loseUser = dbLoser?.Username ?? (!string.IsNullOrWhiteSpace(loserName) ? loserName : (!string.IsNullOrWhiteSpace(finalLoserName) ? finalLoserName : "Desconocido"));



                            var betRecord = new MatchBetRecord

                            {

                                GameId = game.Id,

                                PlayerOneName = !string.IsNullOrWhiteSpace(p1NameFallback) ? p1NameFallback : "Jugador 1",

                                PlayerTwoName = !string.IsNullOrWhiteSpace(p2NameFallback) ? p2NameFallback : "Jugador 2",

                                BetPerPlayer = bet,

                                TotalPot = totalPot,

                                HouseCommission = houseCommission,

                                WinnerPrize = winnerPrize,

                                WinnerUsername = !string.IsNullOrWhiteSpace(winUser) ? winUser : "Desconocido",

                                LoserUsername = !string.IsNullOrWhiteSpace(loseUser) ? loseUser : "Desconocido",

                                EndReason = isSala ? $"[SALA 100%] {reason}" : reason,

                                IsBotMatch = game.IsBotMatch,

                                CreatedAt = DateTime.UtcNow

                            };

                            db.MatchBetRecords.Add(betRecord);



                            if (game.IsBotMatch)

                            {

                                bool humanWon = (winnerConnectionId == game.IdPOne);

                                var botRecord = new BotMatchRecord

                                {

                                    UserId = humanWon ? (finalWinnerDbId ?? (dbWinner?.Id ?? 0)) : (finalLoserDbId ?? (dbLoser?.Id ?? 0)),

                                    Username = humanWon ? (dbWinner?.Username ?? winnerName) : (dbLoser?.Username ?? loserName),

                                    BotId = game.BotId > 0 ? game.BotId : (int?)null,

                                    BotName = !string.IsNullOrEmpty(game.NamePTwo) ? game.NamePTwo : "Cheo",

                                    BetAmount = bet,

                                    UserWon = humanWon,

                                    CoinsWon = humanWon ? (winnerPrize - bet) : 0,

                                    CoinsLost = humanWon ? 0 : bet,

                                    HouseCommission = houseCommission,

                                    HouseProfit = humanWon ? -(winnerPrize - bet) : bet,

                                    UserCoinsBefore = humanWon ? (winnerNewCoins - (winnerPrize - bet)) : (loserNewCoins + bet),

                                    UserCoinsAfter = humanWon ? winnerNewCoins : loserNewCoins,

                                    EndReason = reason,

                                    CreatedAt = DateTime.UtcNow

                                };

                                db.BotMatchRecords.Add(botRecord);

                            }



                            if (isTournamentMatch)

                            {

                                try

                                {

                                    int tournamentId = 0;

                                    string cleanRoom = (game.RoomName ?? "").ToLowerInvariant();

                                    var parts = cleanRoom.Split('-', StringSplitOptions.RemoveEmptyEntries);

                                    if (parts.Length >= 3 && int.TryParse(parts[2], out int parsedTId))

                                    {

                                        tournamentId = parsedTId;

                                    }



                                    var tournament = await db.Tournaments.FirstOrDefaultAsync(t => t.Id == tournamentId);

                                    if (tournament == null)

                                    {

                                        tournament = await db.Tournaments.OrderByDescending(t => t.Id).FirstOrDefaultAsync();

                                        if (tournament != null) tournamentId = tournament.Id;

                                    }



                                    if (tournament != null)

                                    {

                                        payoutTournamentId = tournament.Id;

                                        payoutTournamentName = tournament.Name ?? "";

                                        payoutTournamentBuyIn = tournament.BuyInCoins;

                                        payoutTournamentTotalPot = tournament.TotalPot;

                                        payoutTournamentCommission = tournament.HouseCommission > 0
                                            ? tournament.HouseCommission
                                            : (int)Math.Round(tournament.TotalPot * 0.10);

                                        payoutTournamentPrize = Math.Max(0, tournament.TotalPot - payoutTournamentCommission);

                                        payoutFinalRoomName = $"sala-torneo-{tournament.Id}-final";



                                        var tourneyMatch = await db.TournamentMatches.FirstOrDefaultAsync(m =>

                                            m.TournamentId == tournamentId &&

                                            m.Status != "Finalizado" &&

                                            ((m.PlayerOneId == finalWinnerDbId && m.PlayerTwoId == finalLoserDbId) ||

                                             (m.PlayerOneId == finalLoserDbId && m.PlayerTwoId == finalWinnerDbId)));



                                        if (tourneyMatch == null)

                                        {

                                            if (cleanRoom.Contains("-final"))

                                            {

                                                tourneyMatch = await db.TournamentMatches.FirstOrDefaultAsync(m =>

                                                    m.TournamentId == tournamentId && m.Round == "Final");

                                            }

                                            else if (parts.Length >= 4 && parts[3].StartsWith("m") && int.TryParse(parts[3].Substring(1), out int mIdx))

                                            {

                                                tourneyMatch = await db.TournamentMatches.FirstOrDefaultAsync(m =>

                                                    m.TournamentId == tournamentId && m.Round == "Semifinal" && m.MatchIndex == mIdx);

                                            }

                                        }



                                        if (tourneyMatch != null)

                                        {

                                            payoutTournamentRound = tourneyMatch.Round ?? "";

                                            tourneyMatch.WinnerId = finalWinnerDbId;

                                            tourneyMatch.WinnerUsername = finalWinnerName;

                                            tourneyMatch.Status = "Finalizado";

                                            tourneyMatch.UpdatedAt = DateTime.UtcNow;

                                            tourneyMatch.GameId = game.Id;



                                            if (finalLoserDbId.HasValue)

                                            {

                                                var loserPart = await db.TournamentParticipants.FirstOrDefaultAsync(p =>

                                                    p.TournamentId == tournamentId && p.UserId == finalLoserDbId.Value);

                                                if (loserPart != null)

                                                {

                                                    loserPart.IsEliminated = true;

                                                    loserPart.EliminatedInRound = tourneyMatch.Round;

                                                }

                                            }



                                            if (tourneyMatch.Round == "Semifinal")

                                            {

                                                var finalMatch = await db.TournamentMatches.FirstOrDefaultAsync(m =>

                                                    m.TournamentId == tournamentId && m.Round == "Final");



                                                if (finalMatch != null)

                                                {

                                                    if (tourneyMatch.MatchIndex == 0)

                                                    {

                                                        finalMatch.PlayerOneId = finalWinnerDbId;

                                                        finalMatch.PlayerOneUsername = finalWinnerName;

                                                    }

                                                    else

                                                    {

                                                        finalMatch.PlayerTwoId = finalWinnerDbId;

                                                        finalMatch.PlayerTwoUsername = finalWinnerName;

                                                    }



                                                    if (finalMatch.PlayerOneId.HasValue && finalMatch.PlayerTwoId.HasValue)

                                                    {

                                                        finalMatch.Status = "EnJuego";

                                                        finalMatch.MatchOpenedAtUtc = DateTime.UtcNow;

                                                        finalMatch.UpdatedAt = DateTime.UtcNow;

                                                        tournament.Status = "Final";

                                                        payoutFinalReady = true;

                                                    }

                                                }

                                            }

                                            else if (tourneyMatch.Round == "Final")

                                            {

                                                isTournamentFinal = true;

                                                tournament.Status = "Finalizado";

                                                tournament.WinnerUserId = finalWinnerDbId;

                                                tournament.WinnerUsername = finalWinnerName;

                                                tournament.RunnerUpUserId = finalLoserDbId;

                                                tournament.RunnerUpUsername = finalLoserName;

                                                tournament.FinishedAt = DateTime.UtcNow;



                                                int prize = tournament.TotalPot - tournament.HouseCommission;

                                                if (prize <= 0) prize = (int)Math.Round(tournament.TotalPot * 0.90);



                                                if (dbWinner != null)

                                                {

                                                    dbWinner.Coins += prize;

                                                    winnerNewCoins = dbWinner.Coins;

                                                    winnerPlayer.Coins = winnerNewCoins;

                                                }

                                                winnerPrize = prize;

                                                payoutTournamentPrize = prize;

                                            }



                                            await db.SaveChangesAsync();



                                            if (_staticHubContext != null)

                                            {

                                                await _staticHubContext.Clients.All.SendAsync("TournamentUpdated", new

                                                {

                                                    tournamentId = tournamentId,

                                                    round = tourneyMatch.Round,

                                                    winner = finalWinnerName,

                                                    status = tournament.Status

                                                });

                                            }



                                            GameLogger.Log(game.Id, "TournamentProgress", $"Torneo #{tournamentId}: Partida {tourneyMatch.Round} finalizada. Ganador={finalWinnerName}. Estado={tournament.Status}");

                                        }

                                    }

                                }

                                catch (Exception ex)

                                {

                                    Console.WriteLine($"[Tournament Progress Error] {ex.Message}");

                                }

                            }



                            await db.SaveChangesAsync();



                            GameLogger.Log(game.Id, "ProcessMatchPayout", $"[{(isTournamentMatch ? "TORNEO" : (isSala ? "SALA 100%" : "DUELO 10%"))}] Ganador={dbWinner?.Username ?? winnerName} (Saldo={winnerNewCoins}), Perdedor={dbLoser?.Username ?? loserName} (Saldo={loserNewCoins}), Premio={winnerPrize}, Casa={houseCommission}, Razon={reason}");

                        }

                    }

                }

                catch (Exception ex)

                {

                    Console.WriteLine($"[ProcessMatchPayout Error] {ex.Message}");

                }

            }



            // Notificar SIEMPRE a ambos jugadores para que vean su pantalla final y monedas

            if (_staticHubContext != null)

            {

                try

                {

                    string winnerMessage = isTournamentMatch

                        ? (isTournamentFinal

                            ? $"🏆 ¡¡FELICITACIONES, ERES EL CAMPEÓN DEL TORNEO!! Te llevas el gran pozo de {winnerPrize} monedas."

                            : $"🏆 ¡Victoria épica! Has avanzado a la Gran Final del Torneo.")

                        : (isSala

                            ? $"🏆 ¡Ganaste la partida en sala privada! Tarifa de sala ({bet} monedas) abonada a la plataforma."

                            : $"🏆 ¡Ganaste la partida! Te llevas {winnerPrize} monedas (90% del pozo de {totalPot}). Comisión de sala (10%): {houseCommission} monedas.");



                    string loserMessage = isTournamentMatch

                        ? (isTournamentFinal

                            ? "🥈 Finalizaste como Subcampeón del Torneo. ¡Excelente desempeño en la mesa!"

                            : "Has quedado eliminado del torneo en Semifinales. ¡Buen juego!")

                        : (isSala

                            ? $"Partida en sala privada finalizada. Tarifa de sala ({bet} monedas) abonada a la plataforma."

                            : $"Partida finalizada. Se descontaron {bet} monedas de tu monedero.");



                    await _staticHubContext.Clients.Client(winnerConnectionId).SendAsync("MatchFinishedPayout", new

                    {

                        isWinner = true,

                        isSala = isSala,

                        bet = bet,

                        totalPot = totalPot,

                        houseCommission = houseCommission,

                        winnerPrize = winnerPrize,

                        netGain = isSala ? -bet : (winnerPrize - bet),

                        newBalance = winnerNewCoins,

                        newWins = winnerWins,

                        newLosses = winnerLosses,

                        level = winnerLevel,

                        message = winnerMessage,

                        winnerName = finalWinnerName,

                        loserName = finalLoserName,

                        rivalName = finalLoserName,

                        isTournament = isTournamentMatch,

                        isTournamentFinal = isTournamentFinal,

                        tournamentId = payoutTournamentId,

                        tournamentName = payoutTournamentName,

                        tournamentRound = payoutTournamentRound,

                        tournamentBuyIn = payoutTournamentBuyIn,

                        tournamentTotalPot = payoutTournamentTotalPot,

                        tournamentCommission = payoutTournamentCommission,

                        tournamentPrize = payoutTournamentPrize,

                        finalReady = payoutFinalReady,

                        finalRoomName = payoutFinalRoomName

                    });



                    if (!string.IsNullOrEmpty(loserConnectionId))

                    {

                        await _staticHubContext.Clients.Client(loserConnectionId).SendAsync("MatchFinishedPayout", new

                        {

                            isWinner = false,

                            isSala = isSala,

                            bet = bet,

                            totalPot = totalPot,

                            houseCommission = houseCommission,

                            winnerPrize = winnerPrize,

                            netGain = -bet,

                            newBalance = loserNewCoins,

                            newWins = loserWins,

                            newLosses = loserLosses,

                            level = loserLevel,

                            message = loserMessage,

                            winnerName = finalWinnerName,

                            loserName = finalLoserName,

                            rivalName = finalWinnerName,

                            isTournament = isTournamentMatch,

                            isTournamentFinal = isTournamentFinal,

                            tournamentId = payoutTournamentId,

                            tournamentName = payoutTournamentName,

                            tournamentRound = payoutTournamentRound,

                            tournamentBuyIn = payoutTournamentBuyIn,

                            tournamentTotalPot = payoutTournamentTotalPot,

                            tournamentCommission = payoutTournamentCommission,

                            tournamentPrize = payoutTournamentPrize,

                            finalReady = payoutFinalReady,

                            finalRoomName = payoutFinalRoomName

                        });

                    }



                    // Envío autoritativo al grupo entero de la sala para que ningún socket reconectado quede huérfano

                    var payoutNotice = new

                    {

                        gameId = game.Id,

                        winnerConnectionId = winnerConnectionId,

                        loserConnectionId = loserConnectionId,

                        winnerUsername = finalWinnerName,

                        loserUsername = finalLoserName,

                        winnerId = finalWinnerDbId,

                        loserId = finalLoserDbId,

                        isSala = isSala,

                        bet = bet,

                        totalPot = totalPot,

                        houseCommission = houseCommission,

                        winnerPrize = winnerPrize,

                        winnerNewBalance = winnerNewCoins,

                        loserNewBalance = loserNewCoins,

                        winnerWins = winnerWins,

                        winnerLosses = winnerLosses,

                        loserWins = loserWins,

                        loserLosses = loserLosses,

                        winnerLevel = winnerLevel,

                        loserLevel = loserLevel,

                        reason = reason,

                        winnerMessage = winnerMessage,

                        loserMessage = loserMessage,

                        isTournament = isTournamentMatch,

                        isTournamentFinal = isTournamentFinal,

                        tournamentId = payoutTournamentId,

                        tournamentName = payoutTournamentName,

                        tournamentRound = payoutTournamentRound,

                        tournamentBuyIn = payoutTournamentBuyIn,

                        tournamentTotalPot = payoutTournamentTotalPot,

                        tournamentCommission = payoutTournamentCommission,

                        tournamentPrize = payoutTournamentPrize,

                        finalReady = payoutFinalReady,

                        finalRoomName = payoutFinalRoomName

                    };



                    await _staticHubContext.Clients.Group($"game1vs1_{game.Id}").SendAsync("MatchFinishedPayoutNotice", payoutNotice);

                    if (!string.IsNullOrEmpty(game.RoomName))

                    {

                        await _staticHubContext.Clients.Group(game.RoomName).SendAsync("MatchFinishedPayoutNotice", payoutNotice);

                    }



                    // Búsqueda proactiva del socket actual del perdedor por nombre de usuario por si cambió de ConnectionId

                    lock (users)

                    {

                        string targetLoserUser = finalLoserName;

                        var currentLoserPlayer = users.FirstOrDefault(u => !string.IsNullOrEmpty(u.Name) && u.Name.Equals(targetLoserUser, StringComparison.OrdinalIgnoreCase));

                        if (currentLoserPlayer != null && !string.IsNullOrEmpty(currentLoserPlayer.Id) && currentLoserPlayer.Id != loserConnectionId)

                        {

                            Console.WriteLine($"[ProcessMatchPayout] Re-enviando MatchFinishedPayout al socket reconectado del perdedor: {currentLoserPlayer.Id} ({targetLoserUser})");

                            _ = _staticHubContext.Clients.Client(currentLoserPlayer.Id).SendAsync("MatchFinishedPayout", new

                            {

                                isWinner = false,

                                isSala = isSala,

                                bet = bet,

                                totalPot = totalPot,

                                houseCommission = houseCommission,

                                winnerPrize = winnerPrize,

                                netGain = -bet,

                                newBalance = loserNewCoins,

                                newWins = loserWins,

                                newLosses = loserLosses,

                                level = loserLevel,

                                message = loserMessage,

                                winnerName = finalWinnerName,

                                loserName = finalLoserName,

                                rivalName = finalWinnerName

                            });

                        }

                    }

                }

                catch (Exception ex)

                {

                    Console.WriteLine($"[ProcessMatchPayout Send Error] {ex.Message}");

                }

            }

        }



        // =========================================================================

        // MOTOR AUTÓNOMO DE BOTS VIRTUALES 1 VS 1 (Cheo, Tibisay, Coromoto, El Catire, Rosendo, Oswaldo)

        // =========================================================================



        /// <summary>
        /// Motor estocástico de alternancia orgánica de rachas (1-1, 2-1, 1-2, 2-2).
        /// Garantiza de forma estricta:
        /// 1. El usuario NUNCA gana más de 2 partidas consecutivas (Tope de seguridad de banca).
        /// 2. El usuario NUNCA pierde más de 2 partidas consecutivas (Anti-frustración y retención).
        /// 3. Elimina la monotonía rígida alternando de forma aleatoria tras 1 victoria o 1 derrota.
        /// </summary>
        public static void ApplyUserBotDifficultyLive(int userId, string? username, string? rawDifficulty)
        {
            try
            {
                string cleanName = (username ?? "").Trim().ToLowerInvariant();
                string diff = string.IsNullOrWhiteSpace(rawDifficulty) || rawDifficulty == "general" || rawDifficulty == "global"
                    ? (GamePlayOneVsOne.BotDifficultyMode ?? "medio").Trim().ToLowerInvariant()
                    : rawDifficulty.Trim().ToLowerInvariant();

                if (diff is "favor_40_60" or "favorecido") diff = "favor_jugador";

                lock (games)
                {
                    for (int i = 0; i < games.Count; i++)
                    {
                        var g = games[i];
                        if (g == null || (!g.IsBotMatch && !g.IsSolitaire)) continue;
                        if (!string.IsNullOrEmpty(g.RoomName) && g.RoomName.StartsWith("sala-torneo-", StringComparison.OrdinalIgnoreCase)) continue;

                        bool matchUser = (userId > 0 && g.PlayerOne == userId)
                                      || (!string.IsNullOrEmpty(cleanName) && (g.NamePOne ?? "").Trim().ToLowerInvariant() == cleanName);

                        if (matchUser)
                        {
                            g.BotDifficulty = diff;
                            if (diff == "favor_jugador")
                            {
                                g.MustFavorBotToBreakStreak = false;
                                g.UserBalanceMode = UserBotBalanceMode.Normal;
                                g.IsTargetedForStabilization = false;
                            }
                            else if (diff == "medio")
                            {
                                g.MustFavorUserToBreakStreak = false;
                                g.MustFavorBotToBreakStreak = false;
                                g.UserBalanceMode = UserBotBalanceMode.BalancedGradualEdge;
                                g.IsTargetedForStabilization = false;
                            }
                            else if (diff == "dificil")
                            {
                                g.MustFavorUserToBreakStreak = false;
                                g.MustFavorBotToBreakStreak = true;
                                g.UserBalanceMode = UserBotBalanceMode.DefendHouse;
                                g.IsTargetedForStabilization = true;
                            }
                            else // facil
                            {
                                g.MustFavorBotToBreakStreak = false;
                                g.UserBalanceMode = UserBotBalanceMode.Normal;
                                g.IsTargetedForStabilization = false;
                            }
                            Console.WriteLine($"[LiveBotCalibration] Partida activa #{g.Id} de {g.NamePOne} actualizada en caliente a modo '{diff}'.");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[LiveBotCalibration] Error al actualizar partida en vivo: {ex.Message}");
            }
        }

        public static void ApplyGlobalBotDifficultyLive(string rawMode, HashSet<int>? skipUserIds = null)
        {
            try
            {
                string diff = (rawMode ?? "medio").Trim().ToLowerInvariant();
                if (diff != "facil" && diff != "medio" && diff != "dificil") diff = "medio";

                int updated = 0;
                lock (games)
                {
                    foreach (var g in games)
                    {
                        if (g == null || (!g.IsBotMatch && !g.IsSolitaire)) continue;
                        if (!string.IsNullOrEmpty(g.RoomName) && g.RoomName.StartsWith("sala-torneo-", StringComparison.OrdinalIgnoreCase)) continue;
                        if (skipUserIds != null && g.PlayerOne > 0 && skipUserIds.Contains(g.PlayerOne)) continue;

                        g.BotDifficulty = diff;
                        if (diff == "dificil")
                        {
                            g.MustFavorUserToBreakStreak = false;
                            g.MustFavorBotToBreakStreak = true;
                            g.UserBalanceMode = UserBotBalanceMode.DefendHouse;
                            g.IsTargetedForStabilization = true;
                        }
                        else if (diff == "medio")
                        {
                            g.MustFavorUserToBreakStreak = false;
                            g.MustFavorBotToBreakStreak = false;
                            g.UserBalanceMode = UserBotBalanceMode.BalancedGradualEdge;
                            g.IsTargetedForStabilization = false;
                        }
                        else
                        {
                            g.MustFavorBotToBreakStreak = false;
                            g.UserBalanceMode = UserBotBalanceMode.Normal;
                            g.IsTargetedForStabilization = false;
                        }
                        updated++;
                    }
                }
                Console.WriteLine($"[LiveBotCalibration] Modo global '{diff}' aplicado en caliente a {updated} partida(s) activa(s).");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[LiveBotCalibration] Error aplicando modo global en vivo: {ex.Message}");
            }
        }

        private static bool EvaluateHouseMoneyAtRisk(
            string mode,
            int currentBet,
            int userNetProfitAgainstBot,
            int userTodayNetProfit,
            int botMatchesCount,
            int userWins)
        {
            if (mode == "facil")
            {
                // Regla 1 (Novato vs Experimentado):
                // Novato (< 5 partidas contra bots Y nivel "Peón de Casona" [Wins <= 10]) -> filtro apagado.
                bool isNovice = (botMatchesCount < 5) && (userWins <= 10);
                if (isNovice)
                {
                    return false;
                }

                // Experimentado en modo facil (50/50) con Opción B:
                // 2 apuestas de margen en todas las mesas (incluyendo 500 y 1000) para permitir 2 partidas limpias.
                int easyAllowedMargin = currentBet * 2;
                return (userNetProfitAgainstBot >= easyAllowedMargin)
                    || (userTodayNetProfit >= easyAllowedMargin)
                    || (userNetProfitAgainstBot + currentBet > easyAllowedMargin)
                    || (userTodayNetProfit + currentBet > easyAllowedMargin);
            }

            // Modos medio / dificil conservan su blindaje financiero original:
            int allowedCoinMargin = (currentBet <= 200) ? currentBet : 0;
            return (userNetProfitAgainstBot >= allowedCoinMargin)
                || (userTodayNetProfit >= allowedCoinMargin)
                || (userNetProfitAgainstBot + currentBet > allowedCoinMargin)
                || (userTodayNetProfit + currentBet > allowedCoinMargin);
        }

        private static (bool MustFavorUser, bool MustFavorBot) CalculateOrganicStreakDecision(
            string mode,
            int consecutiveUserWins,
            int consecutiveBotWins,
            bool isHouseMoneyAtRisk)
        {
            bool isPlayerFavored = mode is "favor_jugador" or "favorecido" or "favor_40_60";

            // 1. LÍMITES INFRANQUEABLES DE RACHA:
            // - Modo "favor_jugador" (60-40 Che): Che puede ganar máx 3 consecutivas (ANTI-DESFALCO). Bot máx 2.
            // - Modo "medio" (60-40 Casa): Bot puede ganar máx 3 consecutivas. Che máx 2.
            // - Modo "facil" (50-50): Ambos máx 2 consecutivas.
            // - Modo "dificil" (85-15 Muro): Bot máx 4 consecutivas. Che máx 2.
            int maxBotConsecutiveWins = mode switch
            {
                "medio" => 3,
                "dificil" => 4,
                _ => 2 // facil y favor_jugador: bot frena en máx 2
            };

            int maxUserConsecutiveWins = isPlayerFavored ? 3 : 2; // EN FAVOR DE CHE: MÁXIMO 3 (CERO DESFALCO)

            // Límite de racha del BOT alcanzado:
            if (consecutiveBotWins >= maxBotConsecutiveWins)
            {
                // Obligatoriamente se corta la racha del bot -> Gana Che
                return (true, false);
            }

            // Límite de racha del USUARIO alcanzado:
            if (consecutiveUserWins >= maxUserConsecutiveWins)
            {
                // CANDADO CRÍTICO ANTI-DESFALCO:
                // Si Che ya ganó su máximo (3 en modo favor, o 2 en modo normal), la banca CORTA OBLIGATORIAMENTE.
                return (false, true);
            }

            // Si está en modo normal/casa y el dinero de la casa está en riesgo, la banca defiende:
            if (!isPlayerFavored && isHouseMoneyAtRisk)
            {
                return (false, true);
            }

            // 2. ALTERNANCIA ORGANICA TRAS 1 VICTORIA DEL USUARIO:
            if (consecutiveUserWins == 1)
            {
                // Regla 2 (Modo facil 50/50): sin corte artificial tras 1 victoria; disputa libre la 2da.
                if (mode == "facil")
                {
                    return (false, false);
                }

                double botCutProbability = mode switch
                {
                    "favor_jugador" or "favorecido" or "favor_40_60" => 0.30, // 60-40 Che: solo 30% de corte (70% busca la 2da)
                    "medio" => 0.75,                                          // 60-40 Casa: corte 75% inmediato (frena al usuario)
                    _ => 0.85
                };

                if (Random.Shared.NextDouble() < botCutProbability)
                {
                    return (false, true); // Corta en 1 victoria -> patron 1-1
                }

                return (false, false); // Permite disputar por la 2da
            }

            // 2.b ALTERNANCIA TRAS 2 VICTORIAS DEL USUARIO:
            if (consecutiveUserWins >= 2)
            {
                if (isPlayerFavored)
                {
                    // En 60-40 Che: un 40% de las veces Che busca una 3ra victoria consecutiva (3 a 1 o 3 a 2)
                    // El 60% restante la banca corta para mantener el equilibrio y no regalar de mas
                    if (Random.Shared.NextDouble() < 0.40 && consecutiveUserWins == 2)
                    {
                        return (true, false); // Che busca la 3ra
                    }
                    return (false, true); // Banca corta tras 2 victorias
                }
                else
                {
                    // EN MODO MEDIO (60% CASA / 40% CHE) Y DIFICIL:
                    // El usuario NUNCA puede ganar 3 consecutivas. La banca CORTA OBLIGATORIAMENTE (100%).
                    return (false, true);
                }
            }

            // 3. ALTERNANCIA ORGANICA TRAS 1 DERROTA DEL USUARIO (1 victoria del bot):
            if (consecutiveBotWins == 1)
            {
                // Regla 2 (Modo facil 50/50): sin alivio forzado tras 1 derrota; disputa libre la 2da.
                if (mode == "facil")
                {
                    return (false, false);
                }

                double userReliefProbability = mode switch
                {
                    "favor_jugador" or "favorecido" or "favor_40_60" => 0.70, // 60-40 Che: 70% de alivio inmediato a Che
                    "medio" => 0.35,                                          // 60-40 Casa: solo 35% de alivio (65% busca la 2da victoria la casa)
                    _ => 0.20
                };

                if (Random.Shared.NextDouble() < userReliefProbability)
                {
                    return (true, false); // Alivio inmediato tras 1 derrota -> patron 1-1
                }

                if (mode == "medio" || mode == "dificil")
                {
                    return (false, true); // En 40/60 Casa y Muro 15/85: la casa asegura activamente su 2da victoria consecutiva
                }

                return (false, false); // Permite al bot buscar la 2da
            }

            // 3.b ALTERNANCIA TRAS 2 DERROTAS DEL USUARIO (2 victorias del bot):
            if (consecutiveBotWins == 2)
            {
                if (mode == "medio")
                {
                    // En 60-40 Casa: un 60% de las veces el bot busca una 3ra victoria consecutiva (patron 3-1 a favor de la casa)
                    if (Random.Shared.NextDouble() < 0.60)
                    {
                        return (false, true); // Bot busca la 3ra
                    }
                    return (true, false); // Alivio tras 2 derrotas
                }
            }

            // 4. ESTADO NEUTRAL (0 y 0)
            if (isPlayerFavored)
            {
                if (Random.Shared.NextDouble() < 0.60) return (true, false); // 60% Che
            }
            else if (mode == "medio")
            {
                if (Random.Shared.NextDouble() < 0.65) return (false, true); // 65% Casa (60-40 Casa)
            }
            else if (mode == "dificil")
            {
                if (Random.Shared.NextDouble() < 0.85) return (false, true);
            }

            return (false, false);
        }

        private static async void ProcessMatchmakingQueueWithBots(object? state)

        {

            if (_staticHubContext == null || _staticScopeFactory == null) return;

            try

            {

                List<MatchQueueItem> expired1v1Items = new List<MatchQueueItem>();

                DateTime now = DateTime.UtcNow;



                lock (queueLock)

                {

                    lock (users)

                    {

                        matchmakingQueue.RemoveAll(q => !users.Any(u => u.Id == q.ConnectionId));

                    }



                    // Identificar jugadores en espera de 1vs1 que ya alcanzaron su ventana aleatoria (30 a 40 segundos)

                    var candidates = matchmakingQueue.Where(q => q.Mode == "1 vs 1" && (now - q.EnqueuedAt).TotalSeconds >= q.TargetBotWaitSeconds).ToList();

                    foreach (var item in candidates)

                    {

                        matchmakingQueue.Remove(item);

                        expired1v1Items.Add(item);

                    }

                }



                if (expired1v1Items.Count == 0) return;



                List<User> virtualBots = new List<User>();

                using (var scope = _staticScopeFactory.CreateScope())

                {

                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                    virtualBots = await db.Users.Where(u => u.IsVirtualBot && u.IsActive).ToListAsync();

                    if (virtualBots.Count == 0)

                    {

                        var botNames = new[] { "cheo", "tibisay", "coromoto", "el catire", "rosendo", "oswaldo", "joel", "maría", "maria", "gloria", "la gorda", "pedro", "ramón", "ramon" };

                        virtualBots = await db.Users.Where(u => botNames.Contains(u.Username.ToLower()) && u.IsActive).ToListAsync();

                        foreach (var b in virtualBots) b.IsVirtualBot = true;

                        if (virtualBots.Count > 0) await db.SaveChangesAsync();

                    }

                }



                if (virtualBots.Count == 0)

                {

                    virtualBots = new List<User>

                    {

                        new User { Id = 901, Username = "Cheo", Email = "cheo.bot@pericon.lat", BotDifficulty = "facil", IsVirtualBot = true, IsActive = true },

                        new User { Id = 902, Username = "Tibisay", Email = "tibisay.bot@pericon.lat", BotDifficulty = "facil", IsVirtualBot = true, IsActive = true },

                        new User { Id = 903, Username = "Coromoto", Email = "coromoto.bot@pericon.lat", BotDifficulty = "facil", IsVirtualBot = true, IsActive = true },

                        new User { Id = 904, Username = "El Catire", Email = "elcatire.bot@pericon.lat", BotDifficulty = "facil", IsVirtualBot = true, IsActive = true },

                        new User { Id = 905, Username = "Rosendo", Email = "rosendo.bot@pericon.lat", BotDifficulty = "facil", IsVirtualBot = true, IsActive = true },

                        new User { Id = 906, Username = "Oswaldo", Email = "oswaldo.bot@pericon.lat", BotDifficulty = "facil", IsVirtualBot = true, IsActive = true }

                    };

                }



                foreach (var item in expired1v1Items)

                {

                    var bot = virtualBots[Random.Shared.Next(virtualBots.Count)];



                    string p1 = item.ConnectionId;

                    string p2 = $"BOT_{bot.Id}_{Guid.NewGuid().ToString("N")[..6]}";



                    GamePlayOneVsOne newGame = new GamePlayOneVsOne(p1, p2);

                    newGame.Coins = item.Bet;

                    newGame.IsBotMatch = true;

                    newGame.BotId = bot.Id;



                    GamePlayer q1 = GetPlayerData(p1);

                    string name1 = !string.IsNullOrEmpty(item.PlayerName) && !item.PlayerName.StartsWith("Jugador-")

                        ? item.PlayerName

                        : (!string.IsNullOrEmpty(q1.Name) && !q1.Name.StartsWith("Jugador-") ? q1.Name : "Jugador 1");



                    int uId = 0;

                    if (!string.IsNullOrEmpty(item.UserId)) int.TryParse(item.UserId, out uId);

                    bool isTargeted = GamePlayOneVsOne.IsUserTargetedForStabilization(uId, name1, item.UserId, q1.Email);



                    // Dificultad configurada por el Administrador en el panel:

                    string adminGlobalDiff = (GamePlayOneVsOne.BotDifficultyMode ?? "medio").Trim().ToLowerInvariant();



                    // Consultar historial reciente contra bots y dificultad personalizada del usuario:

                    int consecutiveUserWins = 0;

                    int consecutiveBotWins = 0;

                    int userNetProfitAgainstBot = 0;

                    int userTodayNetProfit = 0;

                    int userCoins = 0;

                    int totalGamesPlayed = 0;

                    int userWins = int.MaxValue;

                    int userBotMatchesCount = int.MaxValue;

                    string userCustomDiff = "";

                    try

                    {

                        using var scope = _staticScopeFactory.CreateScope();

                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();



                        string cleanName = (name1 ?? "").Trim().ToLowerInvariant();
                        var userRecord = await db.Users.FirstOrDefaultAsync(u => (uId > 0 && u.Id == uId) || (!string.IsNullOrEmpty(cleanName) && u.Username.ToLower() == cleanName));

                        if (userRecord != null)

                        {

                            if (!string.IsNullOrWhiteSpace(userRecord.BotDifficulty))

                            {

                                userCustomDiff = userRecord.BotDifficulty.Trim().ToLowerInvariant();

                            }

                            userCoins = userRecord.Coins;

                            totalGamesPlayed = userRecord.Wins + userRecord.Losses;

                            userWins = userRecord.Wins;

                        }



                        var userBotMatches = await db.BotMatchRecords

                            .Where(m => (uId > 0 && m.UserId == uId) || (m.Username != null && m.Username.ToLower() == cleanName))

                            .OrderByDescending(m => m.CreatedAt)

                            .Take(50)

                            .ToListAsync();

                        userBotMatchesCount = userBotMatches.Count;



                        if (userBotMatches.Count > 0 && userBotMatches[0].UserWon)

                        {

                            foreach (var m in userBotMatches)

                            {

                                if (m.UserWon) consecutiveUserWins++;

                                else break;

                            }

                        }

                        else if (userBotMatches.Count > 0 && !userBotMatches[0].UserWon)

                        {

                            foreach (var m in userBotMatches)

                            {

                                if (!m.UserWon) consecutiveBotWins++;

                                else break;

                            }

                        }



                        userNetProfitAgainstBot = userBotMatches.Sum(m => m.CoinsWon) - userBotMatches.Sum(m => m.CoinsLost);

                        newGame.UserNetCoinsAgainstBot = userNetProfitAgainstBot;



                        var vzlaNow = Classes.VenezuelaTime.Now;

                        var todayVzlaStartUtc = vzlaNow.Date.AddHours(4);

                        var todayVzlaEndUtc = todayVzlaStartUtc.AddDays(1);

                        var todayMatches = userBotMatches.Where(m => m.CreatedAt >= todayVzlaStartUtc && m.CreatedAt < todayVzlaEndUtc).ToList();

                        userTodayNetProfit = todayMatches.Sum(m => m.CoinsWon) - todayMatches.Sum(m => m.CoinsLost);

                    }

                    catch (Exception ex)

                    {

                        Console.WriteLine($"[1vs1BotMatchmaking] Error leyendo historial: {ex.Message}");

                    }



                    // Determinar dificultad activa: Dificultad individual de usuario (ej: Che) tiene prioridad;

                    // para el resto de usuarios, la dificultad global configurada por el Administrador en el panel es SOBERANA:

                    string effectiveDiff;

                    if (!string.IsNullOrEmpty(userCustomDiff) && (userCustomDiff == "facil" || userCustomDiff == "medio" || userCustomDiff == "dificil" || userCustomDiff == "favor_jugador" || userCustomDiff == "favorecido" || userCustomDiff == "favor_40_60"))

                    {

                        effectiveDiff = userCustomDiff;

                    }

                    else

                    {

                        effectiveDiff = adminGlobalDiff; // 100% SOBERANO: facil (50-50), medio (70-30) o dificil (85-15)

                    }



                    // ALTERNANCIA ORGÁNICA DINÁMICA DE RACHAS Y BLINDAJE DE BANCA (Regla 1 & Regla 2)
                    string diffModeForStreak = (effectiveDiff is "favor_jugador" or "favorecido" or "favor_40_60")
                        ? "favor_jugador"
                        : (effectiveDiff == "facil" ? "facil" : (effectiveDiff == "medio" ? "medio" : "dificil"));

                    int currentBet = item.Bet;

                    bool isHouseMoneyAtRisk = EvaluateHouseMoneyAtRisk(
                        diffModeForStreak,
                        currentBet,
                        userNetProfitAgainstBot,
                        userTodayNetProfit,
                        userBotMatchesCount,
                        userWins);

                    var (mustFavorUser, mustFavorBot) = CalculateOrganicStreakDecision(
                        diffModeForStreak,
                        consecutiveUserWins,
                        consecutiveBotWins,
                        isHouseMoneyAtRisk);

                    newGame.MustFavorUserToBreakStreak = mustFavorUser;
                    newGame.MustFavorBotToBreakStreak = mustFavorBot;

                    if (diffModeForStreak == "favor_jugador")
                    {
                        newGame.BotDifficulty = "favor_jugador";
                        newGame.UserBalanceMode = UserBotBalanceMode.Normal;
                        newGame.IsTargetedForStabilization = false;
                        Console.WriteLine($"[1vs1BotBalance] MODO 60/40 para {name1}: FavorUser={mustFavorUser}, FavorBot={mustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}.");
                    }
                    else if (diffModeForStreak == "facil")
                    {
                        newGame.BotDifficulty = "facil";
                        newGame.UserBalanceMode = UserBotBalanceMode.Normal;
                        newGame.IsTargetedForStabilization = false;
                        Console.WriteLine($"[1vs1BotBalance] MODO FACIL (50-50) para {name1}: FavorUser={mustFavorUser}, FavorBot={mustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}, NetCoins={userNetProfitAgainstBot}.");
                    }
                    else if (diffModeForStreak == "medio")
                    {
                        newGame.BotDifficulty = "medio";
                        newGame.UserBalanceMode = UserBotBalanceMode.BalancedGradualEdge;
                        newGame.IsTargetedForStabilization = false;
                        Console.WriteLine($"[1vs1BotBalance] MODO MEDIO (70-30) para {name1}: FavorUser={mustFavorUser}, FavorBot={mustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}, NetCoins={userNetProfitAgainstBot}.");
                    }
                    else
                    {
                        newGame.BotDifficulty = "dificil";
                        newGame.UserBalanceMode = UserBotBalanceMode.DefendHouse;
                        newGame.IsTargetedForStabilization = true;
                        Console.WriteLine($"[1vs1BotBalance] MODO DIFICIL (85-15) para {name1}: FavorUser={mustFavorUser}, FavorBot={mustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}.");
                    }

                    newGame.NamePOne = name1;

                    newGame.NamePTwo = bot.Username;

                    newGame.UserIdPOne = item.UserId ?? "";

                    newGame.UserIdPTwo = bot.Id.ToString();

                    newGame.EmailPOne = q1.Email ?? "";

                    newGame.EmailPTwo = bot.Email;

                    newGame.RoomName = $"match-{newGame.Id}";

                    newGame.IsFriendlyRoom = false;



                    lock (users)

                    {

                        var u1 = users.FirstOrDefault(u => u.Id == p1);

                        if (u1 != null && !string.IsNullOrEmpty(name1) && !name1.StartsWith("Jugador-")) u1.Name = name1;

                    }



                    // Sorteo de mano inicial 50% / 50%

                    Random rng = new Random();

                    int startP = rng.Next(2) == 0 ? 1 : 2;

                    newGame.HandStarter = startP;

                    newGame.PlayerTurn = (startP == 1);

                    newGame.HandCount = 1;



                    newGame.Deck.RandomCards();

                    lock (games)
                    {
                        newGame.Id = newGame.GenerateSeed(games);
                        newGame.ShuffleCards_1vs1();
                        games.Add(newGame);
                    }



                    await _staticHubContext.Groups.AddToGroupAsync(p1, $"game1vs1_{newGame.Id}");



                    Console.WriteLine($"[MatchmakingBot] Humano {p1} ({name1}) emparejado con Bot Virtual '{bot.Username}' (Dificultad: {newGame.BotDifficulty}, Espera: {(now - item.EnqueuedAt).TotalSeconds:F1}s). Juego: {newGame.Id}");



                    GameMessage msgP1 = new GameMessage

                    {

                        game = newGame.Id,

                        order = 99,

                        content = $"{p1}|{name1}|{p2}|{bot.Username}|1"

                    };



                    await _staticHubContext.Clients.Client(p1).SendAsync("MatchFound", msgP1);

                }

            }

            catch (Exception ex)

            {

                Console.WriteLine($"[ProcessMatchmakingQueueWithBots Exception] {ex.Message}");

            }

        }



        private static async Task<bool> MaybeExecuteBotInitiateAsk1vs1(GamePlayOneVsOne g)

        {

            if (_staticHubContext == null || g == null) return false;

            if (!g.IsActive || g.HasPaidOut || g.IsFinished || !g.IsBotMatch || g.IsHandTransitioning) return false;



            // En Tumba jamás está permitido pedir (regla inviolable del Pericón Llanero)

            if (g.IsTumbaOne || g.IsTumbaTwo || g.PointsOne >= 9 || g.PointsTwo >= 9 ||

                (g.IsTumbaDeParaAtrasOne && g.PointsOne == 8) || (g.IsTumbaDeParaAtrasTwo && g.PointsTwo == 8))

            {

                return false;

            }



            // Solo se puede pedir si la apuesta actual es 1 y nadie tiene un reto pendiente

            if (g.CurrentStake != 1 || g.Ask369 != 0 || g.PendingAsk369Message != null) return false;



            // El bot no puede volver a pedir si ya fue el último retador sin respuesta

            if (g.LastStakeAsker == 2) return false;



            // No pedir si no le quedan cartas al bot

            if (g.CardsTwo.Count == 0) return false;



            int lifeId = g.Life?.Id ?? -1;

            if (lifeId < 0) return false;



            int handScore = 0;

            int trumpsCount = 0;

            int maxTrumpPower = 0;

            foreach (var c in g.CardsTwo)

            {

                int p = GamePlayOneVsOne.EvaluateCard(c.Id, lifeId);

                handScore += p;

                if (p >= 11) trumpsCount++;

                if (p > maxTrumpPower) maxTrumpPower = p;

            }



            string diff = !string.IsNullOrEmpty(g.BotDifficulty) ? g.BotDifficulty : GamePlayOneVsOne.BotDifficultyMode;



            // Detección de respuesta a carta lanzada por el humano (Pie):

            bool isBotResponding = (g.CurrentLeadMove != null && g.LeadPlayer == 1);

            int leadCardId = -1;

            if (isBotResponding && !string.IsNullOrEmpty(g.CurrentLeadMove?.content))

            {

                var parts = g.CurrentLeadMove.content.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                if (parts.Length > 2 && int.TryParse(parts[2], out int parsedC))

                {

                    leadCardId = parsedC;

                }

            }



            bool botHasWinningCard = false;

            if (isBotResponding && leadCardId >= 0)

            {

                botHasWinningCard = g.CardsTwo.Any(c => GamePlayOneVsOne.DetermineWinner(leadCardId, c.Id, lifeId, true) == "00");

            }



            // Probabilidad base de cantar según fortaleza de la mano y momento

            bool shouldAsk = false;

            bool isHighStake = g.Coins >= 500;

            var phase = g.GetCurrentPhase();



            // REGLA 1 DE RETENCIÓN: EN FASE 1 (Apertura: 0-3 pts), el bot TIENE PROHIBIDO pedir por iniciativa propia

            // para no asustar al usuario ni aplastarlo en la primera mano (a menos que sea apuesta alta >= 500)

            if (!isHighStake && phase == MatchDramatizationPhase.BaitAndHope)

            {

                return false;

            }



            // REGLA 2 DE RETENCIÓN: Cooldown de cantos en Fase 2 y 3.

            // Si el bot ya pidió en la mano actual o previa, no volver a pedir consecutivamente para no saturar la mesa

            if (!isHighStake && (phase == MatchDramatizationPhase.CloseDuel || phase == MatchDramatizationPhase.CriticalZone))

            {

                if (g.LastHandBotAsked == g.HandCount || g.LastHandBotAsked == g.HandCount - 1)

                {

                    return false;

                }

            }



            // REGLA 3: MODULACIÓN DE PROBABILIDAD DE CANTO SEGÚN FASE

            // En Fase 4 (Cierre Letal) o apuestas altas: el bot es 100% contundente

            // En Fase 2 o 3: la probabilidad se modula a ~40% para que la partida sea disputada y no abusiva

            double multiplier = (isHighStake || phase == MatchDramatizationPhase.LethalCloser) ? 1.0 : 0.40;



            // TIP TÁCTICO HUMANO: Remate definitivo cuando el rival ya lanzó primero y el bot tiene en mano la carta que la mata.

            if (isBotResponding && botHasWinningCard)

            {

                bool isDefinitiveTrick = (g.CardsTwo.Count == 1) || (g.RoundTwo >= 1);

                if (isDefinitiveTrick)

                {

                    double killerAskProb = ((diff == "facil" ? 0.75 : (diff == "dificil" ? 0.92 : 0.85))) * multiplier;

                    shouldAsk = Random.Shared.NextDouble() < killerAskProb;

                    if (shouldAsk)

                    {

                        Console.WriteLine($"[Bot Killer Ask] Bot '{g.NamePTwo}' detecta baza definitiva ganada frente a carta rival {leadCardId} (Fase: {phase}). Canta '¡Dame tres!'");

                    }

                }

            }



            // Si no fue remate definitivo de respuesta, evaluar jugadas de desarrollo:

            if (!shouldAsk && g.CardsTwo.Count >= 2)

            {

                // CASO A: Mano dominante en Baza 1 (Mano o Pie con cartas fuertes)

                if (trumpsCount >= 2 || maxTrumpPower >= 22 || handScore >= 45)

                {

                    double askProb = (diff == "facil" ? 0.45 : (diff == "dificil" ? 0.75 : 0.60)) * multiplier;

                    shouldAsk = Random.Shared.NextDouble() < askProb;

                }

                // CASO B: En Baza 2, si el Bot ganó la primera baza (RoundTwo >= 1)

                else if (g.RoundTwo >= 1 && (trumpsCount >= 1 || handScore >= 25))

                {

                    double askProb = (diff == "facil" ? 0.55 : (diff == "dificil" ? 0.85 : 0.70)) * multiplier;

                    shouldAsk = Random.Shared.NextDouble() < askProb;

                }

                // CASO C: Farol humano (Bluff) - solo en Fase 4 o apuestas altas

                else if (handScore < 30 && (isHighStake || phase == MatchDramatizationPhase.LethalCloser))

                {

                    double bluffProb = diff == "facil" ? 0.05 : 0.10;

                    shouldAsk = Random.Shared.NextDouble() < bluffProb;

                    if (shouldAsk)

                    {

                        Console.WriteLine($"[Bot Bluff] Bot '{g.NamePTwo}' ejecuta farol (score: {handScore}). Pide '¡Dame tres!'");

                    }

                }

            }

            // En última baza saliendo de mano el bot con carta mayor (>= 22) tras ganar baza previa:

            else if (!shouldAsk && g.CardsTwo.Count == 1 && !isBotResponding && maxTrumpPower >= 22 && g.RoundTwo >= 1)

            {

                double leadAskProb = (diff == "facil" ? 0.60 : 0.80) * multiplier;

                shouldAsk = Random.Shared.NextDouble() < leadAskProb;

                if (shouldAsk)

                {

                    Console.WriteLine($"[Bot Lead Last Trick Ask] Bot '{g.NamePTwo}' sale en última baza con triunfo mayor {maxTrumpPower} (Fase: {phase}). Canta '¡Dame tres!'");

                }

            }



            if (!shouldAsk) return false;



            g.LastHandBotAsked = g.HandCount;



            Console.WriteLine($"[BotInitiateAsk1vs1] Bot '{g.NamePTwo}' canta 'Dame tres' en partida {g.Id}. Triunfos: {trumpsCount}, Score: {handScore}");



            // Delay natural de pensamiento humano (1.4s a 2.3s)

            await Task.Delay(Random.Shared.Next(1400, 2300));



            // Revalidar estado tras el delay

            if (!g.IsActive || g.HasPaidOut || g.IsFinished || g.CurrentStake != 1 || g.Ask369 != 0 || g.PendingAsk369Message != null)

            {

                return false;

            }



            g.Ask369 = 1;

            g.LastStakeAsker = 2; // Bot es 2

            g.LastTurnActionAt = DateTime.UtcNow;



            GameMessage askData = new GameMessage

            {

                game = g.Id,

                order = 76,

                content = "1"

            };

            g.PendingAsk369Message = askData;



            if (!string.IsNullOrEmpty(g.IdPOne))

            {

                await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("Asked369Game", askData);

            }

            await _staticHubContext.Clients.Group($"game1vs1_{g.Id}").SendAsync("Asked369Game", askData);



            if (Random.Shared.NextDouble() < 0.45)

            {

                _ = TriggerBotTaunt(g, "pide_guapo", "¡Pide si eres guapo!", "🔥", 350);

            }



            return true;

        }



        private static async Task ExecuteBotMove1vs1(int gameId)

        {

            if (_staticHubContext == null) return;

            if (!_botActingGames.TryAdd(gameId, 1))
            {
                Console.WriteLine($"[ExecuteBotMove1vs1] Ya existe una ejecución en curso para el juego {gameId}. Omitiendo duplicada.");
                return;
            }

            try

            {

                int numg = -1;

                lock (games)

                {

                    numg = games.FindIndex(g => g.Id == gameId);

                }

                if (numg < 0 || numg >= games.Count) return;



                var targetGame = games[numg];

                if (!targetGame.IsActive || targetGame.HasPaidOut || targetGame.IsFinished || !targetGame.IsBotMatch) return;



                // Si hay un reto 3-6-9 pendiente en pantalla, no lanzar cartas hasta que se resuelva

                if (targetGame.PendingAsk369Message != null) return;



                // EVALUACIÓN DE RETO ('Dame tres') DEL BOT ANTES DE JUGAR:

                if (await MaybeExecuteBotInitiateAsk1vs1(targetGame))

                {

                    // El bot cantó 'Dame tres'. Esperar respuesta del humano antes de lanzar carta.

                    return;

                }



                // CASO 1: El bot sale de MANO (Lead play) -> La mesa está vacía

                if (targetGame.CurrentLeadMove == null)

                {

                    if (targetGame.CardsTwo.Count == 0) return;



                    Card cardToPlay = targetGame.PopCardTwo(false);

                    targetGame.CardPlayed = cardToPlay;



                    GameMessage sentence = new GameMessage

                    {

                        game = gameId,

                        order = 84,

                        content = $"{targetGame.IdPTwo} {targetGame.IdPOne} {cardToPlay.Id} 0"

                    };



                    targetGame.CurrentLeadMove = sentence;

                    targetGame.LeadPlayer = 2; // Bot es P2

                    targetGame.PlayerTurn = true; // Turno pasa al humano para responder

                    targetGame.LastTurnActionAt = DateTime.UtcNow;



                    Console.WriteLine($"[BotMove1vs1 LEAD] Bot '{targetGame.NamePTwo}' lanzó carta {cardToPlay.Id} (Mesa vacía). Esperando respuesta de humano ({targetGame.IdPOne}).");



                    await _staticHubContext.Clients.Client(targetGame.IdPOne).SendAsync("ResponseCard1vs1", sentence);

                    await _staticHubContext.Clients.Group($"game1vs1_{gameId}").SendAsync("ResponseCard1vs1", sentence);

                }

                // CASO 2: El bot RESPONDE a la carta en mesa del humano (Pie)

                else

                {

                    if (targetGame.LeadPlayer != 1) return; // Solo responder si el humano fue el que salió



                    int leadCardId = 0;

                    if (!string.IsNullOrEmpty(targetGame.CurrentLeadMove.content))

                    {

                        var parts = targetGame.CurrentLeadMove.content.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                        if (parts.Length > 2 && int.TryParse(parts[2], out int parsedC))

                        {

                            leadCardId = parsedC;

                        }

                    }



                    Card botCard = targetGame.PopCardTwo(false, leadCardId);

                    int respCardId = botCard.Id;



                    Console.WriteLine($"[BotMove1vs1 RESP] Bot '{targetGame.NamePTwo}' responde con carta {respCardId} a la salida {leadCardId} del humano.");



                    await ResolveBotResponsePlay1vs1(numg, leadCardId, respCardId);

                }

            }

            catch (Exception ex)

            {

                Console.WriteLine($"[ExecuteBotMove1vs1 Exception] {ex.Message}");

            }
            finally
            {
                _botActingGames.TryRemove(gameId, out _);
            }

        }



        private static async Task ResolveBotResponsePlay1vs1(int numg, int cardone, int cardtwo)

        {

            if (numg < 0 || numg >= games.Count || _staticHubContext == null) return;

            var targetGame = games[numg];



            int cardzero = targetGame.Life?.Id ?? 0;

            string rone = targetGame.RoundOne.ToString();

            string rtwo = targetGame.RoundTwo.ToString();

            string pone = targetGame.PointsOne.ToString();

            string ptwo = targetGame.PointsTwo.ToString();

            string mdef = "";

            string rdef = "";



            bool wasInTumbaOne = targetGame.IsTumbaOne;

            bool wasInTumbaTwo = targetGame.IsTumbaTwo;



            bool isTumbaMulti = wasInTumbaOne || wasInTumbaTwo ||

                               targetGame.PointsOne >= 9 || targetGame.PointsTwo >= 9 ||

                               (targetGame.IsTumbaDeParaAtrasOne && targetGame.PointsOne == 8) ||

                               (targetGame.IsTumbaDeParaAtrasTwo && targetGame.PointsTwo == 8);



            bool isCogida = false;

            int cogidaWinner = 0;

            if (!isTumbaMulti && ((cardone == 7 && cardtwo == 0) || (cardone == 0 && cardtwo == 7)))

            {

                isCogida = true;

                cogidaWinner = (cardone == 0) ? 1 : 2;

                if (cogidaWinner == 1) targetGame.PointsOne += 3;

                else targetGame.PointsTwo += 3;

            }



            // cardone = carta de salida del humano, cardtwo = respuesta del bot

            string cardwin = GamePlayOneVsOne.DetermineGame1vs1(cardone, cardtwo, cardzero, true);

            mdef = cardwin;



            bool trickWinnerIsPlayerOne = (cardwin == "1");



            targetGame.PlayerTurn = trickWinnerIsPlayerOne;

            targetGame.LastTurnActionAt = DateTime.UtcNow;



            int stake = targetGame.CurrentStake > 0 ? targetGame.CurrentStake : 1;



            bool isP1Winner = false;

            bool isP2Winner = false;



            if (trickWinnerIsPlayerOne)

            {

                targetGame.RoundOne++;

                rone = targetGame.RoundOne.ToString();

                if (targetGame.RoundOne == 2)

                {

                    targetGame.IsHandTransitioning = true;

                    mdef = "3";

                    targetGame.RoundOne = 0;

                    targetGame.RoundTwo = 0;



                    if (wasInTumbaOne && wasInTumbaTwo)

                    {

                        mdef = "5";

                        isP1Winner = true;

                    }

                    else if (wasInTumbaOne)

                    {

                        mdef = "5";

                        isP1Winner = true;

                    }

                    else if (wasInTumbaTwo)

                    {

                        int oldP1 = targetGame.PointsOne;

                        int oldP2 = targetGame.PointsTwo;

                        targetGame.PointsTwo = Math.Max(0, targetGame.PointsTwo - 3);

                        targetGame.PointsOne += 3;

                        targetGame.UpdateTumbaStatus(oldP1, oldP2);

                    }

                    else

                    {

                        int oldP1 = targetGame.PointsOne;

                        int oldP2 = targetGame.PointsTwo;

                        targetGame.PointsOne += stake;

                        targetGame.UpdateTumbaStatus(oldP1, oldP2);

                    }



                    // Enviar la carta del bot PRIMERO; liquidar después para que el jugador siempre vea la carta decisiva en mesa (Tumba)
                    // (Se invoca ProcessMatchPayoutCore tras SendAsync("ResponseCard1vs1", sentence))

                }

            }

            else

            {

                targetGame.RoundTwo++;

                rtwo = targetGame.RoundTwo.ToString();

                if (targetGame.RoundTwo == 2)

                {

                    targetGame.IsHandTransitioning = true;

                    mdef = "2";

                    targetGame.RoundOne = 0;

                    targetGame.RoundTwo = 0;



                    if (wasInTumbaOne && wasInTumbaTwo)

                    {

                        mdef = "4";

                        isP2Winner = true;

                    }

                    else if (wasInTumbaTwo)

                    {

                        mdef = "4";

                        isP2Winner = true;

                    }

                    else if (wasInTumbaOne)

                    {

                        int oldP1 = targetGame.PointsOne;

                        int oldP2 = targetGame.PointsTwo;

                        targetGame.PointsOne = Math.Max(0, targetGame.PointsOne - 3);

                        targetGame.PointsTwo += 3;

                        targetGame.UpdateTumbaStatus(oldP1, oldP2);

                    }

                    else

                    {

                        int oldP1 = targetGame.PointsOne;

                        int oldP2 = targetGame.PointsTwo;

                        targetGame.PointsTwo += stake;

                        targetGame.UpdateTumbaStatus(oldP1, oldP2);

                    }



                    // Liquidación diferida hasta después de enviar ResponseCard1vs1

                }

            }



            pone = targetGame.PointsOne.ToString();

            ptwo = targetGame.PointsTwo.ToString();



            GameMessage sentence = new GameMessage

            {

                game = targetGame.Id,

                order = 85,

                content = $"{cardone} {cardtwo} {cardzero} {cardwin} {mdef} {rone} {rtwo} {pone} {ptwo}"

            };

            rdef = $"{cardwin} {mdef} {rone} {rtwo} {pone} {ptwo}";



            targetGame.CurrentLeadMove = null;

            targetGame.LeadPlayer = 0;



            // Enviar también al grupo game1vs1_{id} para que un microcorte/reconexión nunca oculte la carta del bot (el cliente deduplica por order+game+content)
            await _staticHubContext.Clients.Client(targetGame.IdPOne).SendAsync("ResponseCard1vs1", sentence);
            await _staticHubContext.Clients.Group($"game1vs1_{targetGame.Id}").SendAsync("ResponseCard1vs1", sentence);

            // Liquidar DESPUÉS de enviar la carta del rival para que el cliente nunca pierda sin ver la carta en Tumba
            if (isP1Winner)
            {
                await ProcessMatchPayoutCore(numg, targetGame.IdPOne, targetGame.IdPTwo, "VictoriaPorPuntos");
            }
            else if (isP2Winner)
            {
                await ProcessMatchPayoutCore(numg, targetGame.IdPTwo, targetGame.IdPOne, "VictoriaPorPuntos");
            }



            // Si la baza concluyó la mano (baza 2) y el juego continúa, programar nuevo reparto automático tras la pausa

            if (targetGame.RoundOne == 0 && targetGame.RoundTwo == 0 && !targetGame.IsFinished && !isP1Winner && !isP2Winner)

            {

                _ = Task.Run(async () =>

                {

                    await Task.Delay(5500);

                    if (!targetGame.IsFinished && targetGame.IsActive && targetGame.RoundOne == 0 && targetGame.RoundTwo == 0)

                    {

                        await ChangeGame1vs1Core(targetGame.Id);

                    }

                });

            }

            // Si el bot ganó la baza y la mano no concluyó, el bot debe salir con su siguiente carta tras la pausa visual del cliente

            else if (!trickWinnerIsPlayerOne && targetGame.RoundOne < 2 && targetGame.RoundTwo < 2 && !targetGame.IsFinished)

            {

                _ = Task.Run(async () =>

                {

                    // Espera calculada: la pausa del cliente dura 2200ms + 850ms de retorno al mazo = 3050ms.

                    // Al esperar entre 3800ms y 4400ms, la mesa queda 100% limpia y sin solapamiento de cartas.

                    await Task.Delay(Random.Shared.Next(3800, 4400));

                    await ExecuteBotMove1vs1(targetGame.Id);

                });

            }

        }



        private static async Task ExecuteBotAnswerStake1vs1(int gameId, int order)

        {

            if (_staticHubContext == null) return;

            try

            {

                int numg = -1;

                lock (games)

                {

                    numg = games.FindIndex(g => g.Id == gameId);

                }

                if (numg < 0 || numg >= games.Count) return;

                var g = games[numg];

                if (!g.IsActive || g.HasPaidOut || g.IsFinished || g.IsHandTransitioning || g.RoundOne >= 2 || (g.CardsTwo.Count == 0 && g.RoundOne > g.RoundTwo))

                {

                    Console.WriteLine($"[ExecuteBotAnswerStake1vs1] Pedir ignorado/rechazado: mano ya resuelta o en transición.");

                    return;

                }



                // En Tumba jamás se puede pedir ni tramitar retos de apuesta

                if (g.IsTumbaOne || g.IsTumbaTwo || g.PointsOne >= 9 || g.PointsTwo >= 9 ||

                    (g.IsTumbaDeParaAtrasOne && g.PointsOne == 8) || (g.IsTumbaDeParaAtrasTwo && g.PointsTwo == 8))

                {

                    Console.WriteLine($"[ExecuteBotAnswerStake1vs1] Pedir ignorado: la partida se encuentra en estado de Tumba.");

                    return;

                }



                int handScore = 0;

                int trumpsCount = 0;

                foreach (var c in g.CardsTwo)

                {

                    int p = GamePlayOneVsOne.EvaluateCard(c.Id, g.Life.Id);

                    handScore += p;

                    if (p >= 11) trumpsCount++;

                }



                string diff = !string.IsNullOrEmpty(g.BotDifficulty) ? g.BotDifficulty : GamePlayOneVsOne.BotDifficultyMode;



                double scoreBotFull = GamePlayOneVsOne.ScoreHand(g.CardsTwo, g.Life.Id);

                double scoreUserFull = GamePlayOneVsOne.ScoreHand(g.CardsOne, g.Life.Id);

                int userTrumpsCount = g.CardsOne.Count(c => GamePlayOneVsOne.EvaluateCard(c.Id, g.Life.Id) >= 11);

                int maxBotPower = g.CardsTwo.Count > 0 ? g.CardsTwo.Max(c => GamePlayOneVsOne.EvaluateCard(c.Id, g.Life.Id)) : 0;

                int maxUserPower = g.CardsOne.Count > 0 ? g.CardsOne.Max(c => GamePlayOneVsOne.EvaluateCard(c.Id, g.Life.Id)) : 0;



                // Detectar si el usuario tiene la mano ganadora o ya ganó la primera baza con carta superior

                bool userHasWinningHand = (scoreUserFull > scoreBotFull && userTrumpsCount >= trumpsCount) ||

                                          (g.RoundOne >= 1 && maxUserPower > maxBotPower && g.RoundTwo == 0);



                // CRITERIO HUMANO Y DEFENSA DE LA CASA:

                // Si el bot no tiene triunfos o si en modo medio/dificil el usuario pide 3/6 teniendo la mano ganadora,

                // el bot inteligente dice "¡No quiero!" (cede solo 1 piedra y jamás regala 3 ni 6 piedras).

                double acceptProb;

                if (trumpsCount == 0 && handScore <= 24)

                {

                    acceptProb = 0.03; // 97% de rechazo en mano blanca

                }

                else if (userHasWinningHand && (diff == "dificil" || diff == "medio" || g.MustFavorBotToBreakStreak || g.IsTargetedForStabilization))

                {

                    acceptProb = diff == "dificil" ? 0.0 : 0.05; // Inteligencia defensiva: no caer en la trampa de 3/6 piedras cuando el usuario lleva ventaja

                }

                else if (trumpsCount >= 2 || handScore >= 45 || (scoreBotFull > scoreUserFull && trumpsCount >= 1 && g.RoundTwo >= 1))

                {

                    acceptProb = 0.94; // Mano dominante del bot: acepta con firmeza

                }

                else

                {

                    acceptProb = diff switch

                    {

                        "favor_jugador" => 0.75,

                        "facil" => 0.45,

                        "dificil" => 0.25,

                        _ => 0.30

                    };

                }



                // Si el humano reta o revira teniendo ya su carta lanzada en mesa, evaluar resultado real de esa baza:

                if (g.CurrentLeadMove != null && g.LeadPlayer == 1 && !string.IsNullOrEmpty(g.CurrentLeadMove.content))

                {

                    int oppLeadCard = -1;

                    var parts = g.CurrentLeadMove.content.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

                    if (parts.Length > 2 && int.TryParse(parts[2], out int parsedC)) oppLeadCard = parsedC;

                    if (oppLeadCard >= 0)

                    {

                        bool hasKillerCard = g.CardsTwo.Any(c => GamePlayOneVsOne.DetermineWinner(oppLeadCard, c.Id, g.Life.Id, true) == "00");

                        bool isHandDeciding = (g.RoundTwo >= 1) || (g.CardsTwo.Count == 1);

                        if (hasKillerCard && isHandDeciding)

                        {

                            acceptProb = 0.98; // Baza y mano ganadas en mano: el bot acepta con máxima convicción

                        }

                        else if (!hasKillerCard && (g.RoundOne >= 1 || g.CardsTwo.Count == 1))

                        {

                            acceptProb = 0.0; // El bot no puede matar la carta decisiva en mesa: rechaza siempre para no regalar 3/6 piedras

                        }

                    }

                }



                bool accept = Random.Shared.NextDouble() < acceptProb;



                int chosen = 0;

                if (order == 70 || order == 73)

                {

                    // Humano pidió 3.

                    // Si el bot tiene mano dominante (score >= 50 o 2 triunfos) y accept es true:

                    // Con ~35% de probabilidad el bot revira a 6 ("¡Quiero seis!")

                    if (accept && (handScore >= 50 || trumpsCount >= 2) && Random.Shared.NextDouble() < 0.35)

                    {

                        chosen = 4; // Bot revira a 6!

                    }

                    else

                    {

                        chosen = accept ? 2 : 3;

                    }

                }

                else if (order == 71 || order == 74) chosen = accept ? 5 : 6;

                else if (order == 72 || order == 75) chosen = accept ? 8 : 9;

                else chosen = accept ? 2 : 3;



                await ProcessStakeAnswer1vs1Internal(numg, chosen);

            }

            catch (Exception ex)

            {

                Console.WriteLine($"[ExecuteBotAnswerStake1vs1 Exception] {ex.Message}");

            }

        }



        private static async Task ProcessStakeAnswer1vs1Internal(int numg, int chosen)

        {

            if (numg < 0 || numg >= games.Count || _staticHubContext == null) return;

            var g = games[numg];

            if (!g.IsActive || g.HasPaidOut || g.IsFinished) return;



            GameMessage data = new GameMessage

            {

                game = g.Id,

                order = 77

            };



            int oldP1 = g.PointsOne;

            int oldP2 = g.PointsTwo;



            switch (chosen)

            {

                case 2: // Bot acepta 3

                    g.CurrentStake = 3;

                    g.Ask369 = 3;

                    g.LastStakeAsker = 1;

                    g.PendingAsk369Message = null;

                    data.content = $"2 {g.PointsOne} {g.PointsTwo}";

                    await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("Answered369Game", data);

                    // Si al bot le toca jugar ahora (de mano o en respuesta a carta en mesa), reanudar su movimiento:

                    if (g.IsBotMatch)

                    {

                        bool isBotTurn = (g.CurrentLeadMove == null && ((g.RoundOne == 0 && g.RoundTwo == 0 && g.HandStarter == 2) || (g.LeadPlayer == 2)))

                                      || (g.CurrentLeadMove != null && g.LeadPlayer == 1);

                        if (isBotTurn)

                        {

                            _ = Task.Run(async () =>

                            {

                                await Task.Delay(Random.Shared.Next(1400, 2200));

                                await ExecuteBotMove1vs1(g.Id);

                            });

                        }

                    }

                    break;

                case 3: // Bot rechaza 3 -> P1 (humano) gana 1 punto

                    g.Ask369 = -1;

                    g.LastStakeAsker = 0;

                    g.RoundOne = 0;

                    g.RoundTwo = 0;

                    g.PendingAsk369Message = null;

                    g.IsHandTransitioning = true;

                    g.CurrentLeadMove = null;

                    g.LeadPlayer = 0;

                    g.CardsOne.Clear();

                    g.CardsTwo.Clear();

                    g.PointsOne += 1;

                    g.UpdateTumbaStatus(oldP1, oldP2);

                    data.content = $"3 {g.PointsOne} {g.PointsTwo}";

                    await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("Answered369Game", data);

                    {

                        int gId = g.Id;

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(2500);

                            int idx = FindGame1vs1(gId);

                            if (idx >= 0 && idx < games.Count && !games[idx].IsFinished && games[idx].IsActive)

                            {

                                await ChangeGame1vs1Core(gId);

                            }

                        });

                    }

                    break;

                case 4: // Bot revira a 6 (propone 6 al humano)

                    g.LastStakeAsker = 2; // Bot pide 6

                    data.order = 76;

                    data.content = "4";

                    g.PendingAsk369Message = data;

                    if (!string.IsNullOrEmpty(g.IdPOne))

                    {

                        await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("Asked369Game", data);

                    }

                    await _staticHubContext.Clients.Group($"game1vs1_{g.Id}").SendAsync("Asked369Game", data);

                    break;

                case 5: // Bot acepta 6

                    g.CurrentStake = 6;

                    g.Ask369 = 6;

                    g.LastStakeAsker = 1;

                    g.PendingAsk369Message = null;

                    data.content = $"5 {g.PointsOne} {g.PointsTwo}";

                    await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("Answered369Game", data);

                    if (g.IsBotMatch)

                    {

                        bool isBotTurn = (g.CurrentLeadMove == null && ((g.RoundOne == 0 && g.RoundTwo == 0 && g.HandStarter == 2) || (g.LeadPlayer == 2)))

                                      || (g.CurrentLeadMove != null && g.LeadPlayer == 1);

                        if (isBotTurn)

                        {

                            _ = Task.Run(async () =>

                            {

                                await Task.Delay(Random.Shared.Next(1400, 2200));

                                await ExecuteBotMove1vs1(g.Id);

                            });

                        }

                    }

                    break;

                case 6: // Bot rechaza 6 -> P1 gana 3 puntos pactados

                    g.Ask369 = -1;

                    g.LastStakeAsker = 0;

                    g.RoundOne = 0;

                    g.RoundTwo = 0;

                    g.PendingAsk369Message = null;

                    g.IsHandTransitioning = true;

                    g.CurrentLeadMove = null;

                    g.LeadPlayer = 0;

                    g.CardsOne.Clear();

                    g.CardsTwo.Clear();

                    g.PointsOne += 3;

                    g.UpdateTumbaStatus(oldP1, oldP2);

                    data.content = $"6 {g.PointsOne} {g.PointsTwo}";

                    await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("Answered369Game", data);

                    {

                        int gId = g.Id;

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(2500);

                            int idx = FindGame1vs1(gId);

                            if (idx >= 0 && idx < games.Count && !games[idx].IsFinished && games[idx].IsActive)

                            {

                                await ChangeGame1vs1Core(gId);

                            }

                        });

                    }

                    break;

                case 8: // Bot acepta 9

                    g.CurrentStake = 9;

                    g.Ask369 = 9;

                    g.LastStakeAsker = 1;

                    g.PendingAsk369Message = null;

                    data.content = $"8 {g.PointsOne} {g.PointsTwo}";

                    await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("Answered369Game", data);

                    if (g.IsBotMatch)

                    {

                        bool isBotTurn = (g.CurrentLeadMove == null && ((g.RoundOne == 0 && g.RoundTwo == 0 && g.HandStarter == 2) || (g.LeadPlayer == 2)))

                                      || (g.CurrentLeadMove != null && g.LeadPlayer == 1);

                        if (isBotTurn)

                        {

                            _ = Task.Run(async () =>

                            {

                                await Task.Delay(Random.Shared.Next(1400, 2200));

                                await ExecuteBotMove1vs1(g.Id);

                            });

                        }

                    }

                    break;

                case 9: // Bot rechaza 9 -> P1 gana 6 puntos pactados

                    g.Ask369 = -1;

                    g.LastStakeAsker = 0;

                    g.RoundOne = 0;

                    g.RoundTwo = 0;

                    g.PendingAsk369Message = null;

                    g.IsHandTransitioning = true;

                    g.CurrentLeadMove = null;

                    g.LeadPlayer = 0;

                    g.CardsOne.Clear();

                    g.CardsTwo.Clear();

                    g.PointsOne += 6;

                    g.UpdateTumbaStatus(oldP1, oldP2);

                    data.content = $"9 {g.PointsOne} {g.PointsTwo}";

                    await _staticHubContext.Clients.Client(g.IdPOne).SendAsync("Answered369Game", data);

                    {

                        int gId = g.Id;

                        _ = Task.Run(async () =>

                        {

                            await Task.Delay(2500);

                            int idx = FindGame1vs1(gId);

                            if (idx >= 0 && idx < games.Count && !games[idx].IsFinished && games[idx].IsActive)

                            {

                                await ChangeGame1vs1Core(gId);

                            }

                        });

                    }

                    break;

            }

        }



        /// <summary>

        /// Centinela automático en segundo plano que monitorea partidas 1vs1 abandonadas:

        /// - Respeta estrictamente el flujo oficial: si 1 jugador se desconecta o agota sus 30s, el rival ve el modal con 30s adicionales de gracia ("Rival sin internet, esperando reconexión..."), y al terminar la gracia el jugador pulsa "Reclamar Victoria". El centinela NO interfiere ni corta ese flujo.

        /// - Si AMBOS jugadores se desconectan por más de 60 segundos (o la partida queda huérfana en el limbo sin actividad por más de 15 minutos), el centinela cancela la partida y REEMBOLSA el 100% de las monedas a ambos jugadores en la base de datos (evita que la partida quede "tabla" o que las monedas queden atrapadas).

        /// </summary>

        private static async void ScavengeAbandonedGames(object? state)

        {

            if (_staticHubContext == null || _staticScopeFactory == null) return;

            try

            {

                List<GamePlayOneVsOne> activeGames;

                lock (games)

                {

                    activeGames = games.Where(g => !g.IsSolitaire && g.IsActive && !g.HasPaidOut && !g.IsFinished).ToList();

                }



                var now = DateTime.UtcNow;

                // Ventana de gracia tras restaurar partidas desde PostgreSQL (evita cancelar mesas mientras los clientes reconectan)
                if (_lastSnapshotRestoreUtc != DateTime.MinValue && (now - _lastSnapshotRestoreUtc).TotalSeconds < 45)
                {
                    return;
                }



                foreach (var g in activeGames)

                {

                    int numg = -1;

                    lock (games)

                    {

                        numg = games.IndexOf(g);

                    }

                    if (numg < 0) continue;



                    // 1. Verificación en tiempo real de conexiones vivas en SignalR:

                    bool p1Alive = false;

                    bool p2Alive = false;

                    lock (users)

                    {

                        p1Alive = users.Any(u => u.Id == g.IdPOne ||

                            (!string.IsNullOrEmpty(g.NamePOne) && string.Equals(u.Name?.Trim(), g.NamePOne?.Trim(), StringComparison.OrdinalIgnoreCase)));



                        p2Alive = g.IsBotMatch || users.Any(u => u.Id == g.IdPTwo ||

                            (!string.IsNullOrEmpty(g.NamePTwo) && string.Equals(u.Name?.Trim(), g.NamePTwo?.Trim(), StringComparison.OrdinalIgnoreCase)));

                    }



                    // Si están activos en el servidor, jamás considerar desconectados

                    if (p1Alive) g.P1DisconnectedAt = null;

                    if (p2Alive) g.P2DisconnectedAt = null;



                    // Caso A: Partida entre humanos donde AMBOS jugadores están desconectados por más de 60 segundos

                    // -> Reembolso mutuo del 100% de las monedas

                    if (!g.IsBotMatch && !p1Alive && !p2Alive && g.P1DisconnectedAt.HasValue && g.P2DisconnectedAt.HasValue)

                    {

                        var p1Elapsed = (now - g.P1DisconnectedAt.Value).TotalSeconds;

                        var p2Elapsed = (now - g.P2DisconnectedAt.Value).TotalSeconds;

                        if (p1Elapsed >= 60 && p2Elapsed >= 60)

                        {

                            Console.WriteLine($"[GameScavenger] Partida {g.Id} abandonada por ambos jugadores (P1: {p1Elapsed:F0}s, P2: {p2Elapsed:F0}s desconectados). Reembolsando 100% de apuestas...");

                            await RefundAbandonedGame(g);

                            continue;

                        }

                    }



                    // Caso B: Partida contra BOT donde el humano se desconectó por más de 60 segundos (gracia unificada de 60s)
                    if (g.IsBotMatch && !g.IsSolitaire && !p1Alive && g.P1DisconnectedAt.HasValue)
                    {
                        var p1Elapsed = (now - g.P1DisconnectedAt.Value).TotalSeconds;
                        if (p1Elapsed >= 60)
                        {
                            Console.WriteLine($"[GameScavenger] Partida {g.Id} contra bot abandonada por humano (desconectado {p1Elapsed:F0}s). Adjudicando victoria al Bot...");
                            await ExecuteScavengerPayout(numg, g.IdPTwo, g.IdPOne, "AbandonoContraBot");
                            continue;
                        }
                    }



                    // Caso C.0: Mofa del Bot si el humano tarda mucho en tirar carta (> 18s)

                    if (g.IsBotMatch && !g.IsFinished && g.IsActive && g.PlayerTurn == true && p1Alive)

                    {

                        var humanElapsed = (now - g.LastTurnActionAt).TotalSeconds;

                        if (humanElapsed >= 18 && humanElapsed < 24)

                        {

                            _ = TriggerBotTaunt(g, "sopa", "¡Épale, que se te enfría la sopa!", "⏳", 0);

                        }

                    }



                    // Caso C.1: Anti-Stuck Rápido para Bots Virtuales

                    // Si es partida contra bot y el bot está en su turno por más de 6s, forzar su jugada inmediatamente

                    if (g.IsBotMatch && !g.IsFinished && g.IsActive && g.PlayerTurn == false)

                    {

                        var botElapsed = (now - g.LastTurnActionAt).TotalSeconds;

                        if (botElapsed >= 6)

                        {

                            Console.WriteLine($"[GameScavenger] Bot '{g.NamePTwo}' en juego {g.Id} trabado por {botElapsed:F1}s (Lead: {g.CurrentLeadMove == null}). Forzando movimiento...");

                            g.LastTurnActionAt = DateTime.UtcNow;

                            _ = Task.Run(async () => await ExecuteBotMove1vs1(g.Id));

                            continue;

                        }

                    }



                    // Caso C.2: Auto-descongelamiento de partidas activas entre humanos (Anti-Stuck Watchdog)

                    // Si el jugador está conectado pero la partida lleva más de 35s sin acción:

                    if (p1Alive && (now - g.LastTurnActionAt).TotalSeconds >= 35)

                    {

                        // Si la ronda terminó (RoundOne == 0 && RoundTwo == 0) y no se han repartido cartas:

                        if (g.RoundOne == 0 && g.RoundTwo == 0 && !g.IsFinished && g.IsActive)

                        {

                            Console.WriteLine($"[GameScavenger] Partida {g.Id} destrabada: forzando ChangeGame1vs1Core tras inactividad...");

                            g.LastTurnActionAt = DateTime.UtcNow;

                            await ChangeGame1vs1Core(g.Id);

                            continue;

                        }

                    }



                    // Caso D: Partida zombi o huérfana sin actividad por más de 15 minutos en el limbo

                    // Si un jugador sigue conectado y el rival no, darle la victoria al conectado

                    var inactivityMinutes = (now - g.LastTurnActionAt).TotalMinutes;

                    if (inactivityMinutes >= 15)

                    {

                        if (p1Alive && !p2Alive)

                        {

                            Console.WriteLine($"[GameScavenger] Partida {g.Id} inactiva 15m. P1 conectado, P2 desconectado. Victoria para P1...");

                            await ExecuteScavengerPayout(numg, g.IdPOne, g.IdPTwo, "InactividadRival");

                        }

                        else if (!p1Alive && p2Alive && !g.IsBotMatch)

                        {

                            Console.WriteLine($"[GameScavenger] Partida {g.Id} inactiva 15m. P2 conectado, P1 desconectado. Victoria para P2...");

                            await ExecuteScavengerPayout(numg, g.IdPTwo, g.IdPOne, "InactividadRival");

                        }

                        else

                        {

                            Console.WriteLine($"[GameScavenger] Partida {g.Id} verdaderamente huérfana sin jugadores por 15m. Reembolsando...");

                            await RefundAbandonedGame(g);

                        }

                    }

                }



                // 2. Centinela y Anti-Stuck para salas 2 vs 2

                List<(string roomKey, Room2v2Session session)> activeRooms2v2;

                lock (rooms2v2Lock)

                {

                    activeRooms2v2 = rooms2v2.Where(kvp => kvp.Value.GameStarted && !kvp.Value.IsGameOver).Select(kvp => (kvp.Key, kvp.Value)).ToList();

                }



                foreach (var (roomKey, session) in activeRooms2v2)

                {

                    if (session.IsGameOver) continue;



                    // En salas amistosas 2vs2 (sin apuestas de dinero / 'sala-'), NUNCA forzar auto-juego ni desconectar.

                    // Se espera a que los amigos se reconecten tranquilamente a la mesa.

                    bool isFriendly = session.IsFriendlyRoom || roomKey.StartsWith("sala-");

                    if (isFriendly) continue;



                    // A) Auto-ingreso a Tumba si la decisión queda colgada (> 20s)

                    if (session.IsTumbaDecisionPending && (now - session.LastHandDealtAt).TotalSeconds >= 20)

                    {

                        Console.WriteLine($"[Scavenger 2v2] Auto-aceptando Tumba por timeout (20s) en sala '{roomKey}'");

                        lock (rooms2v2Lock)

                        {

                            session.IsTumbaDecisionPending = false;

                            session.LastTurnStartedAt = DateTime.UtcNow;

                        }

                        if (_staticHubContext != null)

                        {

                            await _staticHubContext.Clients.Group(roomKey).SendAsync("TumbaAcceptedNotice2v2", new

                            {

                                seatIndex = session.CurrentTurn,

                                acceptingTeam = (session.CurrentTurn == 0 || session.CurrentTurn == 2) ? 1 : 2,

                                currentTurn = session.CurrentTurn,

                                message = "Tiempo de análisis agotado. Auto-ingreso a la mano de Tumba."

                            });

                        }

                    }



                    // B) Si un turno está bloqueado por desconexión (> 10s) o inactividad prolongada (> 35s)

                    if (!session.IsHandResolving && session.PendingStake == 0 && session.CurrentTrick.Count < 4)

                    {

                        int curTurn = session.CurrentTurn;

                        Seat2v2? seat;

                        double turnElapsed = 0;

                        lock (rooms2v2Lock)

                        {

                            seat = session.Seats.FirstOrDefault(s => s.SeatIndex == curTurn);

                            turnElapsed = (now - session.LastTurnStartedAt).TotalSeconds;

                        }



                        if (seat != null)

                        {

                            bool isDisconnected = !seat.IsConnected;

                            if ((isDisconnected && turnElapsed >= 10) || turnElapsed >= 35)

                            {

                                Console.WriteLine($"[Scavenger 2v2] Auto-jugando turno {curTurn} ({seat.Name}) por {(isDisconnected ? "desconexión (10s)" : "timeout (35s)")} en sala '{roomKey}'");

                                await AutoPlayTurn2v2Static(roomKey, curTurn);

                            }

                        }

                    }

                }

            }

            catch (Exception ex)

            {

                Console.WriteLine($"[GameScavenger Exception] {ex.Message}");

            }

        }



        private static async Task ExecuteScavengerPayout(int numg, string winnerId, string loserId, string reason)

        {

            if (numg < 0 || numg >= games.Count) return;

            var game = games[numg];

            if (!game.IsActive || game.HasPaidOut || game.IsFinished) return;



            await ProcessMatchPayoutCore(numg, winnerId, loserId, reason);



            if (_staticHubContext != null)

            {

                if (!string.IsNullOrEmpty(winnerId))

                {

                    await _staticHubContext.Clients.Client(winnerId).SendAsync("OpponentSurrendered", new

                    {

                        message = "🏆 ¡Tu contrincante se desconectó y no regresó a tiempo! Has ganado la partida."

                    });

                }

                if (!string.IsNullOrEmpty(loserId))

                {

                    await _staticHubContext.Clients.Client(loserId).SendAsync("YouSurrendered", new

                    {

                        message = "Partida perdida por desconexión o inactividad prolongada."

                    });

                }

            }

        }



        private static async Task RefundAbandonedGame(GamePlayOneVsOne game)

        {

            if (game == null || !game.IsActive || game.HasPaidOut || game.IsFinished || game.IsSolitaire || string.IsNullOrEmpty(game.IdPTwo)) return;



            game.IsActive = false;

            game.HasPaidOut = true;

            game.IsFinished = true;

            game.FinishedAt = DateTime.UtcNow;



            int bet = game.Coins > 0 ? game.Coins : 10;



            if (_staticScopeFactory != null)

            {

                try

                {

                    using (var scope = _staticScopeFactory.CreateScope())

                    {

                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();



                        bool alreadyHandled = await db.MatchBetRecords.AnyAsync(m => m.GameId == game.Id);

                        if (!alreadyHandled)

                        {

                            var dbP1 = db.Users.FirstOrDefault(u => 

                                (!string.IsNullOrEmpty(game.UserIdPOne) && u.Id.ToString() == game.UserIdPOne) ||

                                (!string.IsNullOrEmpty(game.NamePOne) && u.Username.ToLower() == game.NamePOne.ToLower()));



                            var dbP2 = db.Users.FirstOrDefault(u => 

                                (!string.IsNullOrEmpty(game.UserIdPTwo) && u.Id.ToString() == game.UserIdPTwo) ||

                                (!string.IsNullOrEmpty(game.NamePTwo) && u.Username.ToLower() == game.NamePTwo.ToLower()));



                            // BLINDAJE CONTABLE ANTI MONEDAS FANTASMA:

                            // En El Pericón las apuestas no se debitan al crear ni iniciar la partida

                            // (se descuentan únicamente al perdedor al finalizar la partida en ProcessMatchPayout).

                            // Por ende, cancelar una partida por abandono mutuo NO debe sumar monedas adicionales.

                            if (dbP1 != null)

                            {

                                Console.WriteLine($"[RefundAbandonedGame] Partida cancelada por abandono mutuo. P1 ({dbP1.Username}) saldo intacto: {dbP1.Coins}");

                            }



                            if (dbP2 != null)

                            {

                                Console.WriteLine($"[RefundAbandonedGame] Partida cancelada por abandono mutuo. P2 ({dbP2.Username}) saldo intacto: {dbP2.Coins}");

                            }



                            var refundRecord = new MatchBetRecord

                            {

                                GameId = game.Id,

                                PlayerOneName = !string.IsNullOrWhiteSpace(game.NamePOne) ? game.NamePOne : (dbP1?.Username ?? "Jugador 1"),

                                PlayerTwoName = !string.IsNullOrWhiteSpace(game.NamePTwo) ? game.NamePTwo : (dbP2?.Username ?? "Jugador 2"),

                                BetPerPlayer = bet,

                                TotalPot = bet * 2,

                                HouseCommission = 0,

                                WinnerPrize = 0,

                                WinnerUsername = "REEMBOLSO",

                                LoserUsername = "REEMBOLSO",

                                EndReason = "ReembolsoPorAbandonoMutuo",

                                IsBotMatch = game.IsBotMatch,

                                CreatedAt = DateTime.UtcNow

                            };

                            db.MatchBetRecords.Add(refundRecord);

                            await db.SaveChangesAsync();



                            GameLogger.Log(game.Id, "RefundAbandonedGame", $"Partida cancelada por abandono mutuo. Reembolsadas {bet} monedas a cada jugador.");

                        }

                    }

                }

                catch (Exception ex)

                {

                    Console.WriteLine($"[RefundAbandonedGame Error] {ex.Message}");

                }

            }



            if (_staticHubContext != null)

            {

                await _staticHubContext.Clients.Group($"game1vs1_{game.Id}").SendAsync("GameAlreadyFinished", new

                {

                    gameId = game.Id,

                    message = "Partida cancelada por desconexión de ambos jugadores. Las monedas apostadas fueron devueltas a ambas cuentas.",

                    redirectTo = "/desk"

                });

            }

        }



        /// <summary>

        /// Procesa la liquidación de apuestas y actualización de victorias/derrotas para partidas 2 vs 2.

        /// </summary>

        private static async Task ProcessMatchPayout2v2Static(string roomKey, Room2v2Session session, int winningTeamOfMatch, string reason)

        {

            if (session == null || session.Seats.Count < 4) return;

            lock (rooms2v2Lock)
            {
                if (session.HasPaidOut) return;
                session.HasPaidOut = true;
                foreach (var st in session.Seats)
                {
                    st.HasRecordedMatch = true;
                }
            }



            bool isSala2v2 = (session.RoomName != null && session.RoomName.StartsWith("sala-", StringComparison.OrdinalIgnoreCase))

                          || (roomKey != null && roomKey.StartsWith("sala-", StringComparison.OrdinalIgnoreCase));



            int betPerPlayer = Math.Max(100, session.Bet);

            int totalPot = betPerPlayer * 4;

            int houseCommission;

            int totalPrize;

            int winnerPrizePerPlayer;



            if (isSala2v2)

            {

                // En salas 2v2: 100% de la tarifa recaudada va para la casa (4 jugadores * betPerPlayer = totalPot)

                houseCommission = totalPot;

                totalPrize = 0;

                winnerPrizePerPlayer = 0;

            }

            else

            {

                // Mesas 2 vs 2 normales: la casa retiene el 10% de comisión de sala (90% pozo a ganadores)

                houseCommission = (int)Math.Round(totalPot * 0.10);

                totalPrize = totalPot - houseCommission;

                winnerPrizePerPlayer = totalPrize / 2;

            }



            try

            {

                var factory = _staticScopeFactory;

                if (factory == null) return;



                using (var scope = factory.CreateScope())

                {

                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();



                    foreach (var seat in session.Seats)

                    {

                        bool isWinner = (seat.Team == winningTeamOfMatch);



                        var dbUser = db.Users.FirstOrDefault(u =>

                            (!string.IsNullOrEmpty(seat.UserId) && u.Id.ToString() == seat.UserId) ||

                            (!string.IsNullOrEmpty(seat.Name) && u.Username.ToLower() == seat.Name.ToLower()));



                        int newBalance = 0;

                        int newWins = 0;

                        int newLosses = 0;

                        string calculatedLevel = "Peón de Casona";



                        if (dbUser != null)

                        {

                            if (isWinner)

                            {

                                if (isSala2v2)

                                {

                                    int deduction = Math.Min(dbUser.Coins, betPerPlayer);

                                    dbUser.Coins -= deduction;

                                }

                                else

                                {

                                    int netGain = Math.Max(0, winnerPrizePerPlayer - betPerPlayer);

                                    dbUser.Coins += netGain;

                                }

                                dbUser.Wins += 1;

                                if (!dbUser.IsVirtualBot)

                                {

                                    var (vetStartUtc, vetEndUtc) = VenezuelaTime.GetTodayRangeUtc();

                                    if (dbUser.LastDailyWinDate == null || dbUser.LastDailyWinDate.Value < vetStartUtc || dbUser.LastDailyWinDate.Value >= vetEndUtc)

                                    {

                                        dbUser.DailyWins = 1;

                                        dbUser.LastDailyWinDate = DateTime.UtcNow;

                                    }

                                    else

                                    {

                                        dbUser.DailyWins += 1;

                                    }

                                }

                            }

                            else

                            {

                                int deduction = Math.Min(dbUser.Coins, betPerPlayer);

                                dbUser.Coins -= deduction;

                                dbUser.BonusCoins = Math.Max(0, dbUser.BonusCoins - deduction);

                                dbUser.Losses += 1;

                            }



                            dbUser.Level = dbUser.GetCalculatedLevel();

                            newBalance = dbUser.Coins;

                            newWins = dbUser.Wins;

                            newLosses = dbUser.Losses;

                            calculatedLevel = dbUser.Level;

                        }



                        if (!string.IsNullOrEmpty(seat.ConnectionId) && _staticHubContext != null)

                        {

                            try

                            {

                                string seatMsg = isWinner

                                    ? (isSala2v2

                                        ? $"🏆 ¡Tu equipo ganó la partida en sala privada! Tarifa de sala ({betPerPlayer} monedas) abonada a la plataforma."

                                        : $"🏆 ¡Tu equipo ganó la partida 2 vs 2! Te llevas {winnerPrizePerPlayer} monedas (90% del pozo). Comisión de sala (10%): {houseCommission / 2} monedas.")

                                    : (isSala2v2

                                        ? $"Partida en sala privada 2 vs 2 finalizada. Tarifa de sala ({betPerPlayer} monedas) abonada a la plataforma."

                                        : $"Partida 2 vs 2 finalizada. Se descontaron {betPerPlayer} monedas de tu monedero.");



                                await _staticHubContext.Clients.Client(seat.ConnectionId).SendAsync("MatchFinishedPayout", new

                                {

                                    isWinner = isWinner,

                                    isSala = isSala2v2,

                                    bet = betPerPlayer,

                                    totalPot = totalPot,

                                    houseCommission = houseCommission,

                                    winnerPrize = winnerPrizePerPlayer,

                                    netGain = isWinner ? (isSala2v2 ? -betPerPlayer : (winnerPrizePerPlayer - betPerPlayer)) : -betPerPlayer,

                                    newBalance = newBalance,

                                    newWins = newWins,

                                    newLosses = newLosses,

                                    level = calculatedLevel,

                                    message = seatMsg

                                });

                            }

                            catch (Exception ex)

                            {

                                Console.WriteLine($"[ProcessMatchPayout2v2 Send Error] {ex.Message}");

                            }

                        }

                    }



                    await db.SaveChangesAsync();



                    var betRecord = new MatchBetRecord

                    {

                        GameId = session.GameId,

                        PlayerOneName = "Equipo 1 (Azul)",

                        PlayerTwoName = "Equipo 2 (Rojo)",

                        BetPerPlayer = betPerPlayer,

                        TotalPot = totalPot,

                        HouseCommission = houseCommission,

                        WinnerPrize = totalPrize,

                        WinnerUsername = winningTeamOfMatch == 1 ? "Equipo Azul" : "Equipo Rojo",

                        LoserUsername = winningTeamOfMatch == 1 ? "Equipo Rojo" : "Equipo Azul",

                        EndReason = isSala2v2 ? $"[SALA 100%] {reason}" : reason,

                        CreatedAt = DateTime.UtcNow

                    };

                    db.MatchBetRecords.Add(betRecord);

                    await db.SaveChangesAsync();



                    GameLogger.Log(session.GameId, "ProcessMatchPayout2v2", $"[{(isSala2v2 ? "SALA 2v2 100%" : "DUELO 2v2 10%")}] Equipo Ganador={winningTeamOfMatch}, Pozo={totalPot}, Casa={houseCommission}, Razon={reason}");

                }

            }

            catch (Exception ex)

            {

                Console.WriteLine($"[ProcessMatchPayout2v2 Error] {ex.Message}");

            }

        }



        private async Task ProcessMatchPayout2v2(string roomKey, Room2v2Session session, int winningTeamOfMatch, string reason)

        {

            await ProcessMatchPayout2v2Static(roomKey, session, winningTeamOfMatch, reason);

        }



        // Métodos de desarrollo de los juegos a modo Solitario



        // Comienzo del juego. Turno del Jugador base



        public async Task StartGameSolitaire()

        {

            GamePlayOneVsOne newgame = new GamePlayOneVsOne(1);

            newgame.PlayerTurn = true;

            GameMessage sentence = new GameMessage();

            newgame.Deck.RandomCards();

            newgame.Id = newgame.GenerateSeed(games);

            sentence.game = newgame.Id;

            sentence.order = 100;

            sentence.content = newgame.StartGame();

            games.Add(newgame);

            await Clients.Caller.SendAsync("SetGameSolitaire", sentence);

        }





        public async Task KeepGameSolitaire(GameMessage move)

        {

            int IdGame = move.game;

            GamePlayOneVsOne actual = GamePlayOneVsOne.SearchPlay(games, IdGame);

            actual.Deck.RandomCards();

            actual.PlayerTurn = !actual.PlayerTurn;

            GameMessage sentence = new GameMessage();

            sentence.game = IdGame;

            sentence.order = 101;

            sentence.content = actual.StartRound();

            await Clients.Caller.SendAsync("PutGameSolitaire", sentence);

        }



        //

        // Movimientos nuevos

        // 



        // Comienzo del juego en Solitario: admite parámetros opcionales de userId y playerLevel para calibrar la dificultad

        public async Task InitGameSol()

        {

            await StartSolitaireInternal(null, null);

        }



        public async Task InitGameSolWithParams(string? userId, string? playerLevel)

        {

            await StartSolitaireInternal(userId, playerLevel, 200);

        }

        public async Task InitGameSolWithParamsAndBet(string? userId, string? playerLevel, int betAmount)

        {

            await StartSolitaireInternal(userId, playerLevel, betAmount);

        }



        private async Task StartSolitaireInternal(string? userId, string? playerLevel, int betAmount = 200)

        {

            string callerId = Context.ConnectionId;

            GamePlayOneVsOne newgame = new GamePlayOneVsOne(1);

            newgame.IdPOne = callerId;

            newgame.IsSolitaire = true;

            newgame.IsBotMatch = true;

            newgame.Coins = Math.Clamp(betAmount > 0 ? betAmount : 200, 10, 5000);

            newgame.LastTurnActionAt = DateTime.UtcNow;

            newgame.PlayerTurn = true;

            newgame.ChoiceTurn = newgame.PlayerTurn;

            newgame.Deck.RandomCards();

            newgame.Id = newgame.GenerateSeed(games);

            newgame.UserIdPOne = userId ?? string.Empty;



            if (!string.IsNullOrWhiteSpace(userId) && int.TryParse(userId, out int uId))

            {

                newgame.PlayerOne = uId;

                try

                {

                    using (var scope = _scopeFactory.CreateScope())

                    {

                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                        var dbUser = db.Users.FirstOrDefault(u => u.Id == uId);

                        if (dbUser != null)

                        {

                            newgame.NamePOne = dbUser.Username;

                            newgame.EmailPOne = dbUser.Email ?? "";

                            if (string.IsNullOrWhiteSpace(playerLevel))

                            {

                                newgame.PlayerLevel = dbUser.GetCalculatedLevel();

                            }

                        }



                        // SISTEMA DE EQUILIBRIO FINANCIERO Y CONTROL ANTIRACHAS CONTRA EL BOT (OPERACIÓN DIARIA 60/40)

                        // 1. Obtener historial del usuario contra el bot

                        var userBotMatches = db.BotMatchRecords

                            .Where(m => m.UserId == uId || (m.Username != null && m.Username.ToLower() == newgame.NamePOne.ToLower()))

                            .ToList();



                        int userCoinsWonAgainstBot = userBotMatches.Sum(m => m.CoinsWon);

                        int userCoinsLostAgainstBot = userBotMatches.Sum(m => m.CoinsLost);

                        int userNetProfitAgainstBot = userCoinsWonAgainstBot - userCoinsLostAgainstBot;

                        newgame.UserNetCoinsAgainstBot = userNetProfitAgainstBot;



                        // 2. Control diario (Horario de Venezuela UTC-4): cada día arranca en cero estadísticas y balance

                        var vzlaNow = Classes.VenezuelaTime.Now;

                        var todayVzlaStartUtc = vzlaNow.Date.AddHours(4);

                        var todayVzlaEndUtc = todayVzlaStartUtc.AddDays(1);



                        var todayBotMatches = db.BotMatchRecords

                            .Where(m => m.CreatedAt >= todayVzlaStartUtc && m.CreatedAt < todayVzlaEndUtc)

                            .ToList();



                        int todayTotal = todayBotMatches.Count;

                        int todayBotWins = todayBotMatches.Count(m => !m.UserWon);

                        int todayUserWins = todayBotMatches.Count(m => m.UserWon);

                        double todayBotWinRate = todayTotal > 0 ? (double)todayBotWins / todayTotal : 0.60;

                        int todayHouseProfit = todayBotMatches.Sum(m => m.HouseProfit);



                        // Partidas de este usuario hoy

                        var userTodayBotMatches = todayBotMatches

                            .Where(m => m.UserId == uId || (m.Username != null && m.Username.ToLower() == newgame.NamePOne.ToLower()))

                            .ToList();

                        int userTodayTotal = userTodayBotMatches.Count;

                        int userTodayWins = userTodayBotMatches.Count(m => m.UserWon);

                        int userTodayLosses = userTodayBotMatches.Count(m => !m.UserWon);

                        int userTodayCoinsWon = userTodayBotMatches.Sum(m => m.CoinsWon);

                        int userTodayCoinsLost = userTodayBotMatches.Sum(m => m.CoinsLost);

                        int userTodayNetProfit = userTodayCoinsWon - userTodayCoinsLost;



                        // 3. Calcular rachas consecutivas recientes (tanto derrotas como victorias)

                        var recentBotMatches = userBotMatches.OrderByDescending(m => m.CreatedAt).Take(15).ToList();

                        int consecutiveBotWins = 0;

                        int consecutiveUserWins = 0;



                        if (recentBotMatches.Count > 0 && recentBotMatches[0].UserWon)

                        {

                            foreach (var m in recentBotMatches)

                            {

                                if (m.UserWon) consecutiveUserWins++;

                                else break;

                            }

                        }

                        else if (recentBotMatches.Count > 0 && !recentBotMatches[0].UserWon)

                        {

                            foreach (var m in recentBotMatches)

                            {

                                if (!m.UserWon) consecutiveBotWins++;

                                else break;

                            }

                        }



                        bool isManuallyTargeted = GamePlayOneVsOne.IsUserTargetedForStabilization(uId, newgame.NamePOne);



                        // =========================================================================

                        // PLAN B AUTÓNOMO (FRENO FINANCIERO Y ANTIDESFALCO DE LA CASA)

                        // Se activa automáticamente sin necesidad de que el administrador esté pendiente cuando:

                        // 1. El usuario acumula 2 o más victorias consecutivas contra el bot (corta rachas abusivas).

                        // 2. El usuario lleva un beneficio neto hoy >= 1,000 monedas.

                        // 3. El usuario ha jugado >= 3 partidas hoy y su tasa de victoria supera el 65% (violando el margen 60/40).

                        // 4. El beneficio global histórico del usuario contra el bot supera +2,000 monedas.

                        // =========================================================================

                        // 4. Determinar dificultad activa (Individual de usuario o Global de la Casa):

                        string userCustomDiff = "";

                        var userRecord = db.Users.FirstOrDefault(u => u.Id == uId || (!string.IsNullOrEmpty(newgame.NamePOne) && u.Username == newgame.NamePOne));

                        if (userRecord != null && !string.IsNullOrWhiteSpace(userRecord.BotDifficulty))

                        {

                            userCustomDiff = userRecord.BotDifficulty.Trim().ToLowerInvariant();

                        }



                        string adminGlobalDiff = (GamePlayOneVsOne.BotDifficultyMode ?? "medio").Trim().ToLowerInvariant();



                        string effectiveDiff = (!string.IsNullOrEmpty(userCustomDiff) && (userCustomDiff == "facil" || userCustomDiff == "medio" || userCustomDiff == "dificil" || userCustomDiff == "favor_jugador" || userCustomDiff == "favorecido" || userCustomDiff == "favor_40_60"))



                            ? userCustomDiff



                            : adminGlobalDiff;







                        bool isFavoredDiff = effectiveDiff is "favor_jugador" or "favorecido" or "favor_40_60";



                        // ALTERNANCIA ORGÁNICA DINÁMICA DE RACHAS Y BLINDAJE DE BANCA EN SOLITARIO (Regla 1 & Regla 2)
                        string diffModeForStreak = isFavoredDiff
                            ? "favor_jugador"
                            : (effectiveDiff == "facil" ? "facil" : (effectiveDiff == "medio" ? "medio" : "dificil"));

                        int currentBet = newgame.Coins;
                        int solUserWins = userRecord?.Wins ?? int.MaxValue;
                        bool isHouseMoneyAtRisk = EvaluateHouseMoneyAtRisk(
                            diffModeForStreak,
                            currentBet,
                            userNetProfitAgainstBot,
                            userTodayNetProfit,
                            userBotMatches.Count,
                            solUserWins);

                        var (solMustFavorUser, solMustFavorBot) = CalculateOrganicStreakDecision(
                            diffModeForStreak,
                            consecutiveUserWins,
                            consecutiveBotWins,
                            isHouseMoneyAtRisk);

                        newgame.MustFavorUserToBreakStreak = solMustFavorUser;
                        newgame.MustFavorBotToBreakStreak = solMustFavorBot;

                        if (diffModeForStreak == "favor_jugador")
                        {
                            newgame.BotDifficulty = "favor_jugador";
                            newgame.UserBalanceMode = UserBotBalanceMode.Normal;
                            newgame.IsTargetedForStabilization = false;
                            Console.WriteLine($"[Solitaire] MODO 60/40 para {newgame.NamePOne}: FavorUser={solMustFavorUser}, FavorBot={solMustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}.");
                        }
                        else if (diffModeForStreak == "facil")
                        {
                            newgame.BotDifficulty = "facil";
                            newgame.UserBalanceMode = UserBotBalanceMode.Normal;
                            newgame.IsTargetedForStabilization = false;
                            Console.WriteLine($"[Solitaire] MODO FACIL (50-50) para {newgame.NamePOne}: FavorUser={solMustFavorUser}, FavorBot={solMustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}.");
                        }
                        else if (diffModeForStreak == "medio")
                        {
                            newgame.BotDifficulty = "medio";
                            newgame.UserBalanceMode = UserBotBalanceMode.BalancedGradualEdge;
                            newgame.IsTargetedForStabilization = false;
                            Console.WriteLine($"[Solitaire] MODO MEDIO (40/60 Casa) para {newgame.NamePOne}: FavorUser={solMustFavorUser}, FavorBot={solMustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}.");
                        }
                        else
                        {
                            newgame.BotDifficulty = "dificil";
                            newgame.UserBalanceMode = UserBotBalanceMode.DefendHouse;
                            newgame.IsTargetedForStabilization = true;
                            Console.WriteLine($"[Solitaire] MODO DIFICIL (85-15) para {newgame.NamePOne}: FavorUser={solMustFavorUser}, FavorBot={solMustFavorBot}, RachaUser={consecutiveUserWins}, RachaBot={consecutiveBotWins}.");
                        }
                    }

                }

                catch (Exception ex)

                {

                    Console.WriteLine($"[BotFinancialBalance] Error al verificar métricas: {ex.Message}");

                }

            }



            if (!string.IsNullOrWhiteSpace(playerLevel))

            {

                newgame.PlayerLevel = playerLevel;

            }



            lock (solitaireLock)

            {

                solitaireSessions[callerId] = newgame;

            }



            lock (games)

            {

                games.Add(newgame);

            }



            GameMessage sentence = new GameMessage();

            sentence.game = newgame.Id;

            sentence.order = 100;

            sentence.content = newgame.StartGame();

            Console.WriteLine($"InitGameSol ejecutado. Cliente: {callerId}, Nivel: {newgame.PlayerLevel}, Juego: {newgame.Id}, Mano: {sentence.content}");

            await Clients.Caller.SendAsync("InitiatedGameSol", sentence);

        }



        public async Task ChangeTurnSol(GameMessage move)

        {

            try

            {

                string callerId = Context.ConnectionId;

                GamePlayOneVsOne? actual = null;

                lock (solitaireLock)

                {

                    solitaireSessions.TryGetValue(callerId, out actual);

                }

                if (actual == null)

                {

                    actual = GamePlayOneVsOne.SearchPlay(games, move.game);

                    lock (solitaireLock)

                    {

                        solitaireSessions[callerId] = actual;

                    }

                }



                // Sincronizar puntajes de Tumba enviados por el cliente

                if (!string.IsNullOrWhiteSpace(move.content))

                {

                    var parts = move.content.Split('-');

                    if (parts.Length >= 2 && int.TryParse(parts[0], out int p1) && int.TryParse(parts[1], out int p2))

                    {

                        int oldP1 = actual.PointsOne;

                        int oldP2 = actual.PointsTwo;

                        actual.PointsOne = p1;

                        actual.PointsTwo = p2;

                        if (parts.Length >= 4 && int.TryParse(parts[2], out int part1) && int.TryParse(parts[3], out int part2))

                        {

                            actual.IsTumbaDeParaAtrasOne = (part1 == 1 && p1 == 8);

                            actual.IsTumbaDeParaAtrasTwo = (part2 == 1 && p2 == 8);

                        }

                        actual.UpdateTumbaStatus(oldP1, oldP2);

                        Console.WriteLine($"[Solitaire] Puntos sincronizados para juego {actual.Id}: P1={actual.PointsOne} (Tumba={actual.IsTumbaOne}), Bot={actual.PointsTwo} (Tumba={actual.IsTumbaTwo})");

                    }

                }



                actual.Deck.RandomCards();

                actual.PlayerTurn = !actual.PlayerTurn;

                actual.ChoiceTurn = actual.PlayerTurn;

                GameMessage sentence = new GameMessage();

                sentence.game = actual.Id;

                sentence.order = 106;

                sentence.content = actual.StartRound();

                Console.WriteLine($"ChangeTurnSol ejecutado. Cliente: {callerId}, Juego: {actual.Id}, Turno: {actual.PlayerTurn}, Mano: {sentence.content}");

                await Clients.Caller.SendAsync("ChangedTurnSol", sentence);

            }

            catch (Exception ex)

            {

                Console.WriteLine($"Error en ChangeTurnSol: {ex.Message}");

            }

        }



        // Proceso de jugada de tirada 

        // (según quién lleva la mano, interpreta la jugada)



        public async Task ProcessGameMove(GameMessage move)

        {

            try

            {

                string callerId = Context.ConnectionId;

                GamePlayOneVsOne? actual = null;

                lock (solitaireLock)

                {

                    solitaireSessions.TryGetValue(callerId, out actual);

                }

                if (actual == null)

                {

                    actual = GamePlayOneVsOne.SearchPlay(games, move.game);

                    lock (solitaireLock)

                    {

                        solitaireSessions[callerId] = actual;

                    }

                }



                bool kindTurn = (move.order == 101);  

                actual.LastTurnActionAt = DateTime.UtcNow;

                GameMessage sentence = actual.SetGameMove(move.content, kindTurn);

                sentence.game = actual.Id;

                Console.WriteLine($"ProcessGameMove ejecutado. Cliente: {callerId}, Juego: {actual.Id}, Carta: {move.content}, Res: {sentence.content}");

                await Clients.Caller.SendAsync("ProcessedGameMove", sentence);

            }

            catch (Exception ex)

            {

                Console.WriteLine($"Error en ProcessGameMove: {ex.Message} \n {ex.StackTrace}");

            }

        }



        public async Task AskInvitation(int One)

        {

            GameMessage sentence = new GameMessage();

            sentence.game = One;

            sentence.order = 110;

            sentence.content = "10";

            await Clients.Others.SendAsync("AskOnevsOne", sentence);

        }



        public async Task AnswerInvitation(GameMessage Zero)

        {

            GameMessage sentence = new GameMessage();

         //   sentence.game = One;

            sentence.order = 111;

            sentence.content = "10";

            await Clients.Others.SendAsync("AnswerOnevsOne", sentence);

        }



        public async Task StartGameOnevsOne(int One, int Two)

        {

            GamePlayOneVsOne newgame = new GamePlayOneVsOne(One, Two);

            newgame.PlayerTurn = true;

            GameMessage sentence = new GameMessage();

            newgame.Deck.RandomCards();

            newgame.Id = newgame.GenerateSeed(games);

            sentence.game = newgame.Id;

            sentence.order = 100;

            sentence.content = newgame.StartGame();

            games.Add(newgame);

            await Clients.Caller.SendAsync("SetGameSolitaire", sentence);

        }



        // ==========================================

        // MATCHMAKING AUTOMÁTICO 1 VS 1

        // ==========================================



        public async Task JoinMatchmaking(string mode, int bet, string playerName = "", string userId = "", string avatarUrl = "")

        {

            string callerId = Context.ConnectionId;

            Console.WriteLine($"JoinMatchmaking recibido. Cliente: {callerId}, Modo: {mode}, Apuesta: {bet}, User: {playerName} ({userId})");

            if (bet > 0 && _staticScopeFactory != null)
            {
                using var scopeCheck = _staticScopeFactory.CreateScope();
                var dbCheck = scopeCheck.ServiceProvider.GetRequiredService<AppDbContext>();
                int parsedUid = 0;
                int.TryParse(userId, out parsedUid);
                var dbCaller = await dbCheck.Users.FirstOrDefaultAsync(u =>
                    (parsedUid > 0 && u.Id == parsedUid) ||
                    (!string.IsNullOrEmpty(playerName) && u.Username.ToLower() == playerName.ToLower()));
                if (dbCaller != null && (!dbCaller.IsActive || dbCaller.Coins < bet))
                {
                    Console.WriteLine($"[SECURITY] JoinMatchmaking rechazado para {dbCaller.Username} (ID {dbCaller.Id}): Active={dbCaller.IsActive}, Coins={dbCaller.Coins}, Bet={bet}");
                    await Clients.Caller.SendAsync("MatchmakingStatus", new { status = "error", message = !dbCaller.IsActive ? "Tu cuenta se encuentra suspendida." : $"Saldo insuficiente ({dbCaller.Coins} monedas) para una mesa de {bet} monedas." });
                    return;
                }
            }



            // GESTIÓN DE MATCHMAKING ALEATORIO PARA 2 CONTRA 2 (4 JUGADORES)

            if (mode == "2 vs 2")

            {

                List<MatchQueueItem> matchedFour = new List<MatchQueueItem>();

                lock (queueLock)

                {

                    // Limpiar sockets desconectados de users o vencidos (> 120s)

                    lock (users)

                    {

                        matchmakingQueue.RemoveAll(q => !users.Any(u => u.Id == q.ConnectionId) || (DateTime.UtcNow - q.EnqueuedAt).TotalSeconds > 120);

                    }



                    matchmakingQueue.RemoveAll(q => q.ConnectionId == callerId || (!string.IsNullOrEmpty(userId) && q.UserId == userId));

                    matchmakingQueue.Add(new MatchQueueItem

                    {

                        ConnectionId = callerId,

                        UserId = userId ?? "",

                        PlayerName = !string.IsNullOrEmpty(playerName) ? playerName : (GetPlayerData(callerId)?.Name ?? "Jugador"),

                        AvatarUrl = avatarUrl ?? "",

                        Mode = mode,

                        Bet = bet,

                        EnqueuedAt = DateTime.UtcNow

                    });



                    var waitingFor2v2 = matchmakingQueue.Where(q => q.Mode == "2 vs 2" && q.Bet == bet).ToList();

                    if (waitingFor2v2.Count >= 4)

                    {

                        matchedFour = waitingFor2v2.Take(4).ToList();

                        foreach (var item in matchedFour)

                        {

                            matchmakingQueue.Remove(item);

                        }

                    }

                }



                if (matchedFour.Count < 4)

                {

                    int currentWaiting = 0;

                    List<string> waitingIds = new List<string>();

                    lock (queueLock)

                    {

                        var list = matchmakingQueue.Where(q => q.Mode == "2 vs 2" && q.Bet == bet).ToList();

                        currentWaiting = list.Count;

                        waitingIds = list.Select(q => q.ConnectionId).ToList();

                    }



                    // Notificar a todos los que esperan en la cola de 2 vs 2 cuántos van (1/4, 2/4, 3/4)

                    foreach (var connId in waitingIds)

                    {

                        await Clients.Client(connId).SendAsync("MatchmakingStatus", new

                        {

                            status = "waiting",

                            message = $"Buscando jugadores para 2 vs 2 ({currentWaiting}/4)...",

                            count = currentWaiting,

                            mode = "2 vs 2"

                        });

                    }

                    return;

                }



                if (matchedFour.Count == 4)

                {

                    // Mezclar aleatoriamente las 4 personas para que nadie sepa de antemano contra quién juega

                    Random rng = new Random();

                    var shuffled = matchedFour.OrderBy(_ => rng.Next()).ToList();

                    string p1 = shuffled[0].ConnectionId;

                    string p2 = shuffled[1].ConnectionId;

                    string p3 = shuffled[2].ConnectionId;

                    string p4 = shuffled[3].ConnectionId;



                    string n1 = !string.IsNullOrEmpty(shuffled[0].PlayerName) ? shuffled[0].PlayerName : (GetPlayerData(p1)?.Name ?? "Jugador");

                    string n2 = !string.IsNullOrEmpty(shuffled[1].PlayerName) ? shuffled[1].PlayerName : (GetPlayerData(p2)?.Name ?? "Jugador");

                    string n3 = !string.IsNullOrEmpty(shuffled[2].PlayerName) ? shuffled[2].PlayerName : (GetPlayerData(p3)?.Name ?? "Jugador");

                    string n4 = !string.IsNullOrEmpty(shuffled[3].PlayerName) ? shuffled[3].PlayerName : (GetPlayerData(p4)?.Name ?? "Jugador");



                    GamePlayTwoVsTwo newGame2v2 = new GamePlayTwoVsTwo(p1, p2, p3, p4);

                    newGame2v2.Coins = bet;

                    newGame2v2.Name1 = n1;

                    newGame2v2.Name2 = n2;

                    newGame2v2.Name3 = n3;

                    newGame2v2.Name4 = n4;

                    newGame2v2.UserId1 = shuffled[0].UserId ?? "";

                    newGame2v2.UserId2 = shuffled[1].UserId ?? "";

                    newGame2v2.UserId3 = shuffled[2].UserId ?? "";

                    newGame2v2.UserId4 = shuffled[3].UserId ?? "";

                    newGame2v2.Email1 = GetPlayerData(p1)?.Email ?? "";

                    newGame2v2.Email2 = GetPlayerData(p2)?.Email ?? "";

                    newGame2v2.Email3 = GetPlayerData(p3)?.Email ?? "";

                    newGame2v2.Email4 = GetPlayerData(p4)?.Email ?? "";



                    newGame2v2.Id = newGame2v2.GenerateSeed(games2vs2);

                    newGame2v2.ShuffleCards_2vs2();

                    games2vs2.Add(newGame2v2);



                    string matchRoomKey = $"match-{newGame2v2.Id}";

                    Room2v2Session matchSession = new Room2v2Session

                    {

                        RoomName = matchRoomKey,

                        Bet = bet,

                        GameStarted = true,

                        CurrentInitHand = newGame2v2.InitHand

                    };

                    matchSession.Seats.Add(new Seat2v2 { SeatIndex = 0, ConnectionId = p1, UserId = shuffled[0].UserId, Name = n1, AvatarUrl = shuffled[0].AvatarUrl, Team = 1, Role = "Anfitrión" });

                    matchSession.Seats.Add(new Seat2v2 { SeatIndex = 1, ConnectionId = p2, UserId = shuffled[1].UserId, Name = n2, AvatarUrl = shuffled[1].AvatarUrl, Team = 2, Role = "Rival 1" });

                    matchSession.Seats.Add(new Seat2v2 { SeatIndex = 2, ConnectionId = p3, UserId = shuffled[2].UserId, Name = n3, AvatarUrl = shuffled[2].AvatarUrl, Team = 1, Role = "Compañero" });

                    matchSession.Seats.Add(new Seat2v2 { SeatIndex = 3, ConnectionId = p4, UserId = shuffled[3].UserId, Name = n4, AvatarUrl = shuffled[3].AvatarUrl, Team = 2, Role = "Rival 2" });



                    lock (rooms2v2Lock)

                    {

                        rooms2v2[matchRoomKey] = matchSession;

                    }



                    for (int i = 0; i < 4; i++)

                    {

                        await Groups.AddToGroupAsync(shuffled[i].ConnectionId, matchRoomKey);

                    }



                    Console.WriteLine($"[Matchmaking 2vs2] 4 Jugadores emparejados: {n1} & {n3} vs {n2} & {n4}. Sala: {matchRoomKey}");



                    for (int i = 0; i < 4; i++)

                    {

                        string targetConn = shuffled[i].ConnectionId;

                        GameMessage msg = new GameMessage

                        {

                            game = newGame2v2.Id,

                            order = 220, // MatchFound2v2

                            content = $"{newGame2v2.Id} {bet} {p1} {n1} {p2} {n2} {p3} {n3} {p4} {n4} {i} {newGame2v2.InitHand} {matchRoomKey}"

                        };

                        await Clients.Client(targetConn).SendAsync("MatchFound2v2", msg);

                    }

                }

                return;

            }



            // 0. VERIFICACIÓN DE PARTIDA ACTIVA PREVIA (VENTANA DE RECONEXIÓN DE 1 MINUTO)

            object? activeMatchNotice = null;

            lock (games)

            {

                var activeGame = games.FirstOrDefault(g =>

                    g.IsActive && !g.IsFinished && !g.HasPaidOut &&

                    ((!string.IsNullOrEmpty(userId) && (g.UserIdPOne == userId.ToString() || g.UserIdPTwo == userId)) ||

                     (!string.IsNullOrEmpty(playerName) && (g.NamePOne.Equals(playerName, StringComparison.OrdinalIgnoreCase) || g.NamePTwo.Equals(playerName, StringComparison.OrdinalIgnoreCase))))

                );



                if (activeGame != null)

                {

                    bool isP1 = (!string.IsNullOrEmpty(userId) && activeGame.UserIdPOne == userId) || 

                                (string.IsNullOrEmpty(userId) && activeGame.NamePOne.Equals(playerName, StringComparison.OrdinalIgnoreCase));

                    DateTime? discAt = isP1 ? activeGame.P1DisconnectedAt : activeGame.P2DisconnectedAt;

                    double elapsed = discAt.HasValue 

                        ? (DateTime.UtcNow - discAt.Value).TotalSeconds 

                        : (DateTime.UtcNow - activeGame.LastTurnActionAt).TotalSeconds;

                    

                    if (elapsed <= 60)

                    {

                        int secondsLeft = Math.Max(1, 60 - (int)elapsed);

                        string oppName = isP1 ? activeGame.NamePTwo : activeGame.NamePOne;



                        var partial = new

                        {

                            id = activeGame.Id,

                            userone = activeGame.IdPOne,

                            nameone = activeGame.NamePOne,

                            usertwo = activeGame.IdPTwo,

                            nametwo = activeGame.NamePTwo,

                            coins = activeGame.Coins,

                            turn = "01",

                            flag = isP1

                        };

                        string serializedDatos = System.Text.Json.JsonSerializer.Serialize(partial);



                        Console.WriteLine($"[JoinMatchmaking] Partida activa detectada para {playerName} ({userId}): Juego {activeGame.Id}, Rival: {oppName}, Quedan {secondsLeft}s.");



                        activeMatchNotice = new

                        {

                            hasActiveMatch = true,

                            gameId = activeGame.Id,

                            roomName = activeGame.RoomName,

                            opponentName = oppName,

                            coins = activeGame.Coins,

                            isPlayerOne = isP1,

                            secondsLeft = secondsLeft,

                            serializedDatos = serializedDatos

                        };

                    }

                    else

                    {

                        Console.WriteLine($"[JoinMatchmaking] Partida {activeGame.Id} para {playerName} expiró ventana de 1 minuto (transcurridos {(int)elapsed}s). Desactivando partida.");

                        activeGame.IsActive = false;

                        activeGame.IsFinished = true;

                    }

                }

            }



            if (activeMatchNotice != null)

            {

                await Clients.Caller.SendAsync("ActiveMatchPending1vs1", activeMatchNotice);

                return;

            }



            MatchQueueItem? matchedPlayer = null;



            lock (queueLock)

            {

                // Limpiar sockets desconectados de users o vencidos (> 120s)

                lock (users)

                {

                    matchmakingQueue.RemoveAll(q => !users.Any(u => u.Id == q.ConnectionId) || (DateTime.UtcNow - q.EnqueuedAt).TotalSeconds > 120);

                }



                // Limpiar entradas previas del mismo jugador

                matchmakingQueue.RemoveAll(q => q.ConnectionId == callerId || (!string.IsNullOrEmpty(userId) && q.UserId == userId));



                // Buscar un contrincante que espere el mismo modo y apuesta

                matchedPlayer = matchmakingQueue.FirstOrDefault(q => q.Mode == mode && q.Bet == bet && q.ConnectionId != callerId);



                if (matchedPlayer != null)

                {

                    matchmakingQueue.Remove(matchedPlayer);

                }

                else

                {

                    matchmakingQueue.Add(new MatchQueueItem

                    {

                        ConnectionId = callerId,

                        UserId = userId ?? "",

                        PlayerName = !string.IsNullOrEmpty(playerName) ? playerName : (GetPlayerData(callerId)?.Name ?? "Jugador"),

                        AvatarUrl = avatarUrl ?? "",

                        Mode = mode,

                        Bet = bet,

                        EnqueuedAt = DateTime.UtcNow

                    });

                }

            }



            if (matchedPlayer == null)

            {

                // Esperando en cola

                await Clients.Caller.SendAsync("MatchmakingStatus", new { status = "waiting", message = "Buscando oponente..." });

            }

            else

            {

                // Se encontró emparejamiento inmediato

                string p1 = matchedPlayer.ConnectionId;

                string p2 = callerId;



                GamePlayOneVsOne newGame = new GamePlayOneVsOne(p1, p2);

                newGame.Coins = matchedPlayer.Bet;

                GamePlayer q1 = GetPlayerData(p1);

                GamePlayer q2 = GetPlayerData(p2);



                string name1 = !string.IsNullOrEmpty(matchedPlayer.PlayerName) && !matchedPlayer.PlayerName.StartsWith("Jugador-")

                    ? matchedPlayer.PlayerName

                    : (!string.IsNullOrEmpty(q1.Name) && !q1.Name.StartsWith("Jugador-") ? q1.Name : "Jugador 1");



                string name2 = !string.IsNullOrEmpty(playerName) && !playerName.StartsWith("Jugador-")

                    ? playerName

                    : (!string.IsNullOrEmpty(q2.Name) && !q2.Name.StartsWith("Jugador-") ? q2.Name : "Jugador 2");



                newGame.NamePOne = name1;

                newGame.NamePTwo = name2;

                newGame.UserIdPOne = matchedPlayer.UserId ?? "";

                newGame.UserIdPTwo = userId ?? "";

                newGame.EmailPOne = q1.Email ?? "";

                newGame.EmailPTwo = q2.Email ?? "";

                newGame.RoomName = $"match-{newGame.Id}";

                newGame.IsFriendlyRoom = false;



                lock (users)

                {

                    var u1 = users.FirstOrDefault(u => u.Id == p1);

                    if (u1 != null && !string.IsNullOrEmpty(name1) && !name1.StartsWith("Jugador-")) u1.Name = name1;

                    var u2 = users.FirstOrDefault(u => u.Id == p2);

                    if (u2 != null && !string.IsNullOrEmpty(name2) && !name2.StartsWith("Jugador-")) u2.Name = name2;

                }



                // Sorteo de mano inicial 50% / 50%

                Random rng = new Random();

                int startP = rng.Next(2) == 0 ? 1 : 2;

                newGame.HandStarter = startP;

                newGame.PlayerTurn = (startP == 1);

                newGame.HandCount = 1;



                newGame.Deck.RandomCards();

                newGame.Id = newGame.GenerateSeed(games);

                newGame.ShuffleCards_1vs1();

                games.Add(newGame);



                await Groups.AddToGroupAsync(p1, $"game1vs1_{newGame.Id}");

                await Groups.AddToGroupAsync(p2, $"game1vs1_{newGame.Id}");



                Console.WriteLine($"[Matchmaking] Emparejados {p1} ({name1}) vs {p2} ({name2}). Juego: {newGame.Id}");



                GameMessage msgP1 = new GameMessage

                {

                    game = newGame.Id,

                    order = 99,

                    content = $"{p1}|{name1}|{p2}|{name2}|1"

                };



                GameMessage msgP2 = new GameMessage

                {

                    game = newGame.Id,

                    order = 99,

                    content = $"{p1}|{name1}|{p2}|{name2}|0"

                };



                await Clients.Client(p1).SendAsync("MatchFound", msgP1);

                await Clients.Client(p2).SendAsync("MatchFound", msgP2);

            }

        }



        public async Task CancelMatchmaking()

        {

            string callerId = Context.ConnectionId;

            lock (queueLock)

            {

                matchmakingQueue.RemoveAll(q => q.ConnectionId == callerId);

            }

            Console.WriteLine($"[Matchmaking] Cancelado por cliente: {callerId}");

            await Clients.Caller.SendAsync("MatchmakingStatus", new { status = "canceled", message = "Búsqueda cancelada" });

        }



        // ==========================================

        // CONSULTA Y ABANDONO DE PARTIDA ACTIVA 1 VS 1 (VENTANA DE 1 MINUTO)

        // ==========================================



        public async Task CheckActiveMatch1vs1(string userId = "", string playerName = "")

        {

            object? activeMatchNotice = null;

            lock (games)

            {

                var activeGame = games.FirstOrDefault(g =>

                    !g.IsSolitaire && !g.IsBotMatch &&

                    !string.IsNullOrEmpty(g.IdPTwo) && !string.IsNullOrEmpty(g.NamePTwo) &&

                    g.IsActive && !g.IsFinished && !g.HasPaidOut &&

                    ((!string.IsNullOrEmpty(userId) && (g.UserIdPOne == userId.ToString() || g.UserIdPTwo == userId)) ||

                     (!string.IsNullOrEmpty(playerName) && (g.NamePOne.Equals(playerName, StringComparison.OrdinalIgnoreCase) || g.NamePTwo.Equals(playerName, StringComparison.OrdinalIgnoreCase))))

                );



                if (activeGame != null)

                {

                    bool isP1 = (!string.IsNullOrEmpty(userId) && activeGame.UserIdPOne == userId) || 

                                (string.IsNullOrEmpty(userId) && activeGame.NamePOne.Equals(playerName, StringComparison.OrdinalIgnoreCase));

                    DateTime? discAt = isP1 ? activeGame.P1DisconnectedAt : activeGame.P2DisconnectedAt;

                    double elapsed = discAt.HasValue 

                        ? (DateTime.UtcNow - discAt.Value).TotalSeconds 

                        : (DateTime.UtcNow - activeGame.LastTurnActionAt).TotalSeconds;

                    

                    if (elapsed <= 60)

                    {

                        int secondsLeft = Math.Max(1, 60 - (int)elapsed);

                        string oppName = isP1 ? activeGame.NamePTwo : activeGame.NamePOne;



                        var partial = new

                        {

                            id = activeGame.Id,

                            userone = activeGame.IdPOne,

                            nameone = activeGame.NamePOne,

                            usertwo = activeGame.IdPTwo,

                            nametwo = activeGame.NamePTwo,

                            coins = activeGame.Coins,

                            turn = "01",

                            flag = isP1

                        };

                        string serializedDatos = System.Text.Json.JsonSerializer.Serialize(partial);



                        Console.WriteLine($"[CheckActiveMatch1vs1] Partida activa encontrada para {playerName} ({userId}): Juego {activeGame.Id}, Rival: {oppName}, Quedan {secondsLeft}s.");



                        activeMatchNotice = new

                        {

                            hasActiveMatch = true,

                            gameId = activeGame.Id,

                            roomName = activeGame.RoomName,

                            opponentName = oppName,

                            coins = activeGame.Coins,

                            isPlayerOne = isP1,

                            secondsLeft = secondsLeft,

                            serializedDatos = serializedDatos

                        };

                    }

                    else

                    {

                        Console.WriteLine($"[CheckActiveMatch1vs1] Partida {activeGame.Id} para {playerName} expiró ventana de 1 minuto (transcurridos {(int)elapsed}s). Desactivando partida.");

                        activeGame.IsActive = false;

                        activeGame.IsFinished = true;

                    }

                }

            }



            if (activeMatchNotice != null)

            {

                await Clients.Caller.SendAsync("ActiveMatchPending1vs1", activeMatchNotice);

            }

            else

            {

                await Clients.Caller.SendAsync("ActiveMatchPending1vs1", new

                {

                    hasActiveMatch = false

                });

            }

        }



        public async Task AbandonActiveMatch1vs1(int gameId, bool isPlayerOne)

        {

            Console.WriteLine($"[AbandonActiveMatch1vs1] Jugador solicita abandonar partida activa: Juego {gameId}, IsPlayerOne: {isPlayerOne}");

            int numg = FindGame1vs1(gameId);

            if (numg == -1) return;



            var game = games[numg];

            if (!game.IsActive || game.IsFinished || game.HasPaidOut) return;



            // BLINDAJE: Si es solitario, bot o no hay un segundo jugador humano real en la partida, cancelar limpiamente sin multas ni cobros

            if (game.IsSolitaire || game.IsBotMatch || string.IsNullOrEmpty(game.IdPTwo) || string.IsNullOrEmpty(game.NamePTwo))

            {

                Console.WriteLine($"[AbandonActiveMatch1vs1] Partida {gameId} es solitaria o incompleta. Cancelando sin penalización.");

                game.IsActive = false;

                game.IsFinished = true;

                return;

            }



            if (Context.ConnectionId == game.IdPOne) isPlayerOne = true;

            else if (Context.ConnectionId == game.IdPTwo) isPlayerOne = false;



            string loserId = isPlayerOne ? game.IdPOne : game.IdPTwo;

            string winnerId = isPlayerOne ? game.IdPTwo : game.IdPOne;



            await ProcessMatchPayout(numg, winnerId, loserId, "AbandonoVoluntario");



            if (!string.IsNullOrEmpty(winnerId))

            {

                await Clients.Client(winnerId).SendAsync("OpponentSurrendered", new

                {

                    message = "🏆 ¡Tu contrincante decidió abandonar la partida! Has ganado la partida."

                });

            }



            if (!string.IsNullOrEmpty(loserId))

            {

                await Clients.Client(loserId).SendAsync("YouSurrendered", new

                {

                    message = "Has abandonado la partida."

                });

            }



            await Clients.Group($"game1vs1_{game.Id}").SendAsync("YouSurrendered", new

            {

                message = "Partida finalizada por abandono."

            });

        }



        // ==========================================

        // GESTIÓN DE DECISIÓN DE TUMBA ("¿Deseas jugar esta ronda?")

        // ==========================================



        public async Task AnswerTumbaDecision(GameMessage move)

        {

            // move.order: 201 = Acepta jugar (-3 si pierde, gana partida si gana)

            //             202 = No acepta jugar (-1 a quien tumba, +1 al rival y nueva mano)

            Console.WriteLine($"AnswerTumbaDecision. Cliente: {Context.ConnectionId}, Orden: {move.order}, Juego: {move.game}");

            int numg = FindGame1vs1(move.game);

            if (numg == -1) return;



            var game = games[numg];

            bool isPlayerOne = (Context.ConnectionId == game.IdPOne);



            if (move.order == 202) // "No juego" -> -1 al que tumba, +1 al rival

            {

                if (isPlayerOne)

                {

                    game.PointsOne = Math.Max(0, game.PointsOne - 1);

                    game.PointsTwo += 1;

                }

                else

                {

                    game.PointsTwo = Math.Max(0, game.PointsTwo - 1);

                    game.PointsOne += 1;

                }



                game.UpdateTumbaStatus();



                // Barajar nueva mano directamente

                game.Deck.RandomCards();

                game.ShuffleCards_1vs1();

                game.PlayerTurn = !game.PlayerTurn;



                GameMessage notify = new GameMessage

                {

                    game = game.Id,

                    order = 203,

                    content = $"{game.PointsOne} {game.PointsTwo} {game.InitHand}"

                };



                await Clients.Client(game.IdPOne).SendAsync("TumbaRoundSkipped", notify);

                await Clients.Client(game.IdPTwo).SendAsync("TumbaRoundSkipped", notify);

            }

            else

            {

                // Acepta jugar la ronda de tumba

                GameMessage notify = new GameMessage

                {

                    game = game.Id,

                    order = 204,

                    content = "accepted"

                };

                await Clients.Client(game.IdPOne).SendAsync("TumbaRoundAccepted", notify);

                await Clients.Client(game.IdPTwo).SendAsync("TumbaRoundAccepted", notify);

            }

        }



        // ==========================================

        // SALAS PRIVADAS AMISTOSAS 1 VS 1

        // ==========================================



        public async Task JoinRoom1v1(string roomName, string playerName, int bet, string userId = "", string avatarUrl = "")

        {

            string callerId = Context.ConnectionId;

            string roomKey = (roomName ?? "sala-1v1").Trim().ToLowerInvariant();

            if (string.IsNullOrEmpty(playerName) || playerName == "nulo")

            {

                playerName = $"Jugador-{callerId.Substring(0, Math.Min(4, callerId.Length))}";

            }

            // Blindaje de mesas de torneo: solo los dos jugadores asignados al cruce pueden entrar
            if (roomKey.StartsWith("sala-torneo-", StringComparison.OrdinalIgnoreCase) && _scopeFactory != null)
            {
                try
                {
                    var parts = roomKey.Split('-', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4 && int.TryParse(parts[2], out int tId))
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                        TournamentMatch? match = null;
                        if (parts[3] == "final")
                        {
                            match = await db.TournamentMatches.AsNoTracking()
                                .FirstOrDefaultAsync(m => m.TournamentId == tId && m.Round == "Final");
                        }
                        else if (parts[3].StartsWith("m") && int.TryParse(parts[3].Substring(1), out int mIdx))
                        {
                            match = await db.TournamentMatches.AsNoTracking()
                                .FirstOrDefaultAsync(m => m.TournamentId == tId && m.Round == "Semifinal" && m.MatchIndex == mIdx);
                        }

                        if (match == null || match.Status != "EnJuego")
                        {
                            await Clients.Caller.SendAsync("RoomFull1v1", new
                            {
                                isTournament = true,
                                tournamentId = tId,
                                status = match?.Status ?? "NoDisponible",
                                message = match?.Status == "Finalizado"
                                    ? "Esta partida del torneo ya concluyó. Revisa la llave para ver tu siguiente cruce o el resultado final."
                                    : "Esta partida del torneo todavía no está activa. Revisa la llave para conocer el estado de tu cruce."
                            });
                            return;
                        }

                        int.TryParse(userId, out int callerUserId);
                        bool matchesId = callerUserId > 0 && (match.PlayerOneId == callerUserId || match.PlayerTwoId == callerUserId);
                        bool matchesName = !string.IsNullOrWhiteSpace(playerName) &&
                            ((!string.IsNullOrWhiteSpace(match.PlayerOneUsername) && match.PlayerOneUsername.Equals(playerName.Trim(), StringComparison.OrdinalIgnoreCase)) ||
                             (!string.IsNullOrWhiteSpace(match.PlayerTwoUsername) && match.PlayerTwoUsername.Equals(playerName.Trim(), StringComparison.OrdinalIgnoreCase)));

                        if (!matchesId && !matchesName)
                        {
                            await Clients.Caller.SendAsync("RoomFull1v1", new { message = "No estás asignado a esta mesa del torneo. Solo los dos jugadores del cruce pueden entrar." });
                            return;
                        }

                        // Modo prueba de torneos con bots: si el rival asignado es un bot virtual, iniciar partida real 1vs1 contra ese bot inmediatamente
                        int? opponentDbId = (match.PlayerOneId == callerUserId || (!string.IsNullOrWhiteSpace(match.PlayerOneUsername) && match.PlayerOneUsername.Equals(playerName.Trim(), StringComparison.OrdinalIgnoreCase)))
                            ? match.PlayerTwoId
                            : match.PlayerOneId;

                        if (opponentDbId.HasValue && opponentDbId.Value > 0)
                        {
                            var opponentUser = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == opponentDbId.Value);
                            if (opponentUser != null && opponentUser.IsVirtualBot)
                            {
                                string botConnId = $"BOT_{opponentUser.Id}";
                                GamePlayOneVsOne? existingBotGame = null;
                                lock (games)
                                {
                                    existingBotGame = games.FirstOrDefault(g =>
                                        g != null && g.IsActive && !g.IsFinished && !g.HasPaidOut &&
                                        g.IsBotMatch && string.Equals(g.RoomName, roomKey, StringComparison.OrdinalIgnoreCase));
                                    if (existingBotGame != null)
                                    {
                                        existingBotGame.IdPOne = callerId;
                                        existingBotGame.P1DisconnectedAt = null;
                                    }
                                }

                                GamePlayOneVsOne botGame;
                                if (existingBotGame != null)
                                {
                                    botGame = existingBotGame;
                                }
                                else
                                {
                                    botGame = new GamePlayOneVsOne(callerId, botConnId)
                                    {
                                        Coins = 0, // Entrada ya descontada al inscribirse en el torneo
                                        IsBotMatch = true,
                                        BotId = opponentUser.Id,
                                        BotDifficulty = "facil", // Torneo: siempre 50/50 puro, sin ventaja de la casa
                                        UserBalanceMode = UserBotBalanceMode.Normal,
                                        IsTargetedForStabilization = false,
                                        MustFavorBotToBreakStreak = false,
                                        MustFavorUserToBreakStreak = false,
                                        NamePOne = playerName,
                                        NamePTwo = opponentUser.Username,
                                        UserIdPOne = callerUserId > 0 ? callerUserId.ToString() : userId,
                                        UserIdPTwo = opponentUser.Id.ToString(),
                                        RoomName = roomKey,
                                        IsFriendlyRoom = false,
                                        IsActive = true
                                    };

                                    Random botRng = new Random();
                                    int botStartP = botRng.Next(2) == 0 ? 1 : 2;
                                    botGame.HandStarter = botStartP;
                                    botGame.PlayerTurn = (botStartP == 1);
                                    botGame.HandCount = 1;
                                    botGame.Deck.RandomCards();

                                    lock (games)
                                    {
                                        botGame.Id = botGame.GenerateSeed(games);
                                        botGame.ShuffleCards_1vs1();
                                        games.Add(botGame);
                                    }
                                }

                                lock (rooms1v1Lock)
                                {
                                    rooms1v1[roomKey] = new Room1v1Session
                                    {
                                        RoomName = roomKey,
                                        Bet = 0,
                                        GameStarted = true,
                                        GameId = botGame.Id
                                    };
                                }

                                await Groups.AddToGroupAsync(callerId, $"game1vs1_{botGame.Id}");

                                GameMessage botMsgP1 = new GameMessage
                                {
                                    game = botGame.Id,
                                    order = 99,
                                    content = $"{callerId}|{playerName}|{botConnId}|{opponentUser.Username}|1"
                                };

                                Console.WriteLine($"[TournamentBot] Partida de torneo iniciada en {roomKey}: {playerName} vs Bot '{opponentUser.Username}' (Juego #{botGame.Id})");
                                await Clients.Client(callerId).SendAsync("MatchFound", botMsgP1);
                                return;
                            }
                        }
                    }
                    else
                    {
                        await Clients.Caller.SendAsync("RoomFull1v1", new { message = "Identificador de mesa de torneo inválido." });
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Tournament Join Auth Error] {ex.Message}");
                }
            }



            bool isTourneyRoom = roomKey.StartsWith("sala-torneo-", StringComparison.OrdinalIgnoreCase);

            // Blindaje de Salas Privadas 1v1: tarifa mínima obligatoria de 100 monedas (cero partidas gratis)
            if (!isTourneyRoom && _scopeFactory != null)
            {
                int requiredFee = Math.Max(100, bet);
                bool isReconnectingStarted = false;
                lock (rooms1v1Lock)
                {
                    if (rooms1v1.TryGetValue(roomKey, out var existingSess) && existingSess.GameStarted)
                    {
                        isReconnectingStarted = existingSess.Seats.Any(s =>
                            s.ConnectionId == callerId ||
                            (!string.IsNullOrEmpty(userId) && s.UserId == userId));
                    }
                }

                if (!isReconnectingStarted)
                {
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                        int.TryParse(userId, out int parsedUid);
                        var dbUser = parsedUid > 0
                            ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == parsedUid)
                            : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username.ToLower() == playerName.ToLower());

                        if (dbUser != null && dbUser.Coins < requiredFee)
                        {
                            await Clients.Caller.SendAsync("RoomFull1v1", new
                            {
                                isInsufficientCoins = true,
                                message = $"Saldo insuficiente. Crear o unirte a una sala privada cuesta {requiredFee} monedas (tienes {dbUser.Coins})."
                            });
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[JoinRoom1v1 Balance Check Error] {ex.Message}");
                    }
                }
            }

            Room1v1Session session;

            Seat2v2? assignedSeat = null;

            bool shouldStart = false;



            lock (rooms1v1Lock)

            {

                if (!rooms1v1.TryGetValue(roomKey, out session!))

                {

                    bool isTourney = (roomName ?? "").StartsWith("sala-torneo-", StringComparison.OrdinalIgnoreCase);

                    session = new Room1v1Session

                    {

                        RoomName = roomName ?? "sala-1v1",

                        Bet = isTourney ? 0 : Math.Max(100, bet)

                    };

                    rooms1v1[roomKey] = session;

                }



                // Limpiar desconectados si no ha iniciado la partida (después de 120s)

                if (!session.GameStarted)

                {

                    session.Seats.RemoveAll(s => !s.IsConnected && s.DisconnectedAt.HasValue && (DateTime.UtcNow - s.DisconnectedAt.Value).TotalSeconds > 120);

                }



                // Buscar si ya existe por ConnectionId o UserId

                Seat2v2? existing = session.Seats.FirstOrDefault(s => s.ConnectionId == callerId || (!string.IsNullOrEmpty(userId) && s.UserId == userId));

                if (existing != null)

                {

                    existing.ConnectionId = callerId;

                    existing.IsConnected = true;

                    existing.Name = playerName;

                    existing.DisconnectedAt = null;

                    assignedSeat = existing;

                }

                else if (session.Seats.Count < 2)

                {

                    int nextSeatIdx = session.Seats.Count == 0 ? 0 : (session.Seats[0].SeatIndex == 0 ? 1 : 0);

                    assignedSeat = new Seat2v2

                    {

                        SeatIndex = nextSeatIdx,

                        ConnectionId = callerId,

                        UserId = userId ?? "",

                        Name = playerName,

                        AvatarUrl = avatarUrl ?? "",

                        IsConnected = true

                    };

                    session.Seats.Add(assignedSeat);

                }



                if (session.Seats.Count == 2 && !session.GameStarted)

                {

                    session.GameStarted = true;

                    shouldStart = true;

                }

            }



            await Groups.AddToGroupAsync(callerId, roomKey);



            if (assignedSeat == null)

            {

                await Clients.Caller.SendAsync("RoomFull1v1", new { message = "La sala 1 vs 1 ya cuenta con 2 jugadores completos." });

                return;

            }



            var roomState = new

            {

                roomName = session.RoomName,

                bet = session.Bet,

                seats = session.Seats.OrderBy(s => s.SeatIndex).ToList(),

                mySeatIndex = assignedSeat.SeatIndex,

                isFull = session.Seats.Count >= 2,

                gameStarted = session.GameStarted

            };



            await Clients.Group(roomKey).SendAsync("RoomUpdate1v1", roomState);



            if (shouldStart)

            {

                var seat0 = session.Seats.First(s => s.SeatIndex == 0);

                var seat1 = session.Seats.First(s => s.SeatIndex == 1);



                string p1 = seat0.ConnectionId;

                string p2 = seat1.ConnectionId;

                string name1 = !string.IsNullOrWhiteSpace(seat0.Name) ? seat0.Name : "Jugador 1";

                string name2 = !string.IsNullOrWhiteSpace(seat1.Name) ? seat1.Name : "Jugador 2";



                GamePlayOneVsOne newGame = new GamePlayOneVsOne(p1, p2);

                newGame.Coins = session.Bet;

                newGame.NamePOne = name1;

                newGame.NamePTwo = name2;

                newGame.UserIdPOne = seat0.UserId;

                newGame.UserIdPTwo = seat1.UserId;

                newGame.RoomName = session.RoomName;

                newGame.IsFriendlyRoom = session.RoomName.StartsWith("sala-", StringComparison.OrdinalIgnoreCase);



                Random rng = new Random();

                int startP = rng.Next(2) == 0 ? 1 : 2;

                newGame.HandStarter = startP;

                newGame.PlayerTurn = (startP == 1);

                newGame.HandCount = 1;



                newGame.Deck.RandomCards();

                newGame.Id = newGame.GenerateSeed(games);

                newGame.ShuffleCards_1vs1();

                games.Add(newGame);

                session.GameId = newGame.Id;



                await Groups.AddToGroupAsync(p1, $"game1vs1_{newGame.Id}");

                await Groups.AddToGroupAsync(p2, $"game1vs1_{newGame.Id}");



                Console.WriteLine($"[Room1v1] Partida iniciada en {roomKey}. Juego #{newGame.Id} ({name1} vs {name2})");



                GameMessage msgP1 = new GameMessage

                {

                    game = newGame.Id,

                    order = 99,

                    content = $"{p1}|{name1}|{p2}|{name2}|1"

                };

                GameMessage msgP2 = new GameMessage

                {

                    game = newGame.Id,

                    order = 99,

                    content = $"{p1}|{name1}|{p2}|{name2}|0"

                };



                await Clients.Client(p1).SendAsync("MatchFound", msgP1);

                await Clients.Client(p2).SendAsync("MatchFound", msgP2);

            }

        }



        public Task<object> GetRoomInfo(string roomName)

        {

            string key = (roomName ?? "").Trim().ToLowerInvariant();

            if (!key.StartsWith("sala-") && !key.StartsWith("match-"))

            {

                key = $"sala-{key}";

            }



            lock (rooms1v1Lock)

            {

                if (rooms1v1.TryGetValue(key, out var s1))

                {

                    return Task.FromResult<object>(new { exists = true, mode = "1v1", roomName = s1.RoomName, count = s1.Seats.Count, isFull = s1.Seats.Count >= 2, gameStarted = s1.GameStarted });

                }

            }



            lock (rooms2v2Lock)

            {

                if (rooms2v2.TryGetValue(key, out var s2))

                {

                    return Task.FromResult<object>(new { exists = true, mode = "2v2", roomName = s2.RoomName, count = s2.Seats.Count, isFull = s2.Seats.Count >= 4, gameStarted = s2.GameStarted });

                }

            }



            return Task.FromResult<object>(new { exists = false });

        }



        public async Task JoinVoice1vs1(int gameId, int seatIndex)

        {

            string roomKey = $"game1vs1_{gameId}";

            await Groups.AddToGroupAsync(Context.ConnectionId, roomKey);

            Console.WriteLine($"[Voice1vs1] Cliente {Context.ConnectionId} unido al canal de voz {roomKey} en asiento {seatIndex}");

        }



        // ==========================================

        // SALAS MULTIJUGADOR 2 VS 2 (USUARIO VS USUARIO)

        // ==========================================



        public async Task JoinRoom2v2(string roomName, string playerName, int bet, int preferredSlot = -1, string userId = "", string avatarUrl = "")

        {

            string callerId = Context.ConnectionId;

            string roomKey = (roomName ?? "sala-pericon").Trim().ToLowerInvariant();

            if (string.IsNullOrEmpty(playerName) || playerName == "nulo")

            {

                playerName = $"Jugador-{callerId.Substring(0, Math.Min(4, callerId.Length))}";

            }



            // Blindaje de Salas 2v2: tarifa mínima obligatoria de 100 monedas (cero partidas gratis)
            int effectiveBet2v2 = Math.Max(100, bet);
            if (_scopeFactory != null)
            {
                bool isReconnectingStarted2v2 = false;
                lock (rooms2v2Lock)
                {
                    if (rooms2v2.TryGetValue(roomKey, out var existingSess2v2) && existingSess2v2.GameStarted)
                    {
                        isReconnectingStarted2v2 = existingSess2v2.Seats.Any(s =>
                            s.ConnectionId == callerId ||
                            (!string.IsNullOrEmpty(userId) && s.UserId == userId));
                    }
                }

                if (!isReconnectingStarted2v2)
                {
                    try
                    {
                        using var scope = _scopeFactory.CreateScope();
                        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                        int.TryParse(userId, out int parsedUid);
                        var dbUser = parsedUid > 0
                            ? await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == parsedUid)
                            : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Username.ToLower() == playerName.ToLower());

                        if (dbUser != null && dbUser.Coins < effectiveBet2v2)
                        {
                            await Clients.Caller.SendAsync("RoomFull2v2", new
                            {
                                isInsufficientCoins = true,
                                message = $"Saldo insuficiente. Crear o unirte a una sala 2 vs 2 cuesta {effectiveBet2v2} monedas (tienes {dbUser.Coins})."
                            });
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[JoinRoom2v2 Balance Check Error] {ex.Message}");
                    }
                }
            }

            Room2v2Session session;

            bool isReconnecting = false;

            Seat2v2? assignedSeat = null;

            bool shouldStartGame = false;

            bool isRoomFull = false;



            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session!))

                {

                    session = new Room2v2Session

                    {

                        RoomName = roomName ?? "sala-pericon",

                        Bet = effectiveBet2v2

                    };

                    rooms2v2[roomKey] = session;

                }



                // Limpiar asientos abandonados en el lobby (más de 120s desconectados si la partida no ha iniciado)

                if (!session.GameStarted)

                {

                    session.Seats.RemoveAll(s => !s.IsConnected && s.DisconnectedAt.HasValue && (DateTime.UtcNow - s.DisconnectedAt.Value).TotalSeconds > 120);

                }



                // 1. Buscar si ya existe por ConnectionId

                Seat2v2? existingSeat = session.Seats.FirstOrDefault(s => s.ConnectionId == callerId);



                // 2. Si no, buscar por UserId si viene provisto

                if (existingSeat == null && !string.IsNullOrEmpty(userId))

                {

                    existingSeat = session.Seats.FirstOrDefault(s => !string.IsNullOrEmpty(s.UserId) && s.UserId == userId);

                }



                // 3. Si no, buscar por nombre (si no es genérico)

                if (existingSeat == null && !string.IsNullOrEmpty(playerName) && playerName != "Jugador" && !playerName.StartsWith("Jugador-"))

                {

                    existingSeat = session.Seats.FirstOrDefault(s => s.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase));

                }



                // 4. Si sigue sin encontrar y hay preferredSlot, verificar si ese asiento está libre o desconectado

                if (existingSeat == null && preferredSlot >= 0 && preferredSlot <= 3)

                {

                    var slotSeat = session.Seats.FirstOrDefault(s => s.SeatIndex == preferredSlot);

                    if (slotSeat != null && (!slotSeat.IsConnected || slotSeat.ConnectionId == callerId))

                    {

                        // Solo reclamar si no pertenece a otro usuario registrado diferente

                        if (string.IsNullOrEmpty(slotSeat.UserId) || slotSeat.UserId == userId)

                        {

                            existingSeat = slotSeat;

                        }

                    }

                }



                // 5. Si la partida ya inició y hay un asiento desconectado, verificar si coincide con el usuario

                if (existingSeat == null && session.GameStarted)

                {

                    existingSeat = session.Seats.FirstOrDefault(s => !s.IsConnected &&

                        ((!string.IsNullOrEmpty(userId) && s.UserId == userId) ||

                         (!string.IsNullOrEmpty(playerName) && playerName != "Jugador" && !playerName.StartsWith("Jugador-") && s.Name.Equals(playerName, StringComparison.OrdinalIgnoreCase))));



                    // Si no hubo coincidencia exacta, ocupar un asiento desconectado anónimo si no tiene dueño registrado

                    if (existingSeat == null)

                    {

                        existingSeat = session.Seats.FirstOrDefault(s => !s.IsConnected && (string.IsNullOrEmpty(s.UserId) || s.UserId == userId));

                    }

                }



                if (existingSeat != null)

                {

                    existingSeat.ConnectionId = callerId;

                    if (!string.IsNullOrEmpty(userId)) existingSeat.UserId = userId;

                    if (!string.IsNullOrEmpty(playerName) && playerName != "Jugador" && !playerName.StartsWith("Jugador-"))

                    {

                        existingSeat.Name = playerName;

                    }

                    if (!string.IsNullOrEmpty(avatarUrl))

                    {

                        existingSeat.AvatarUrl = avatarUrl;

                    }

                    existingSeat.IsConnected = true;

                    existingSeat.DisconnectedAt = null;

                    assignedSeat = existingSeat;

                    isReconnecting = session.GameStarted;

                }

                else

                {

                    var takenIndices = session.Seats.Select(s => s.SeatIndex).ToHashSet();

                    int freeSeat = -1;



                    // Si el usuario solicita un preferredSlot (0 = Anfitrión, 1 = Rival 1, 2 = Compañero, 3 = Rival 2)

                    if (preferredSlot >= 0 && preferredSlot <= 3 && !takenIndices.Contains(preferredSlot))

                    {

                        freeSeat = preferredSlot;

                    }

                    else

                    {

                        for (int i = 0; i < 4; i++)

                        {

                            if (!takenIndices.Contains(i))

                            {

                                freeSeat = i;

                                break;

                            }

                        }

                    }



                    if (freeSeat != -1)

                    {

                        int team = (freeSeat == 0 || freeSeat == 2) ? 1 : 2;

                        string role = freeSeat switch

                        {

                            0 => "Anfitrión",

                            1 => "Rival 1",

                            2 => "Compañero",

                            3 => "Rival 2",

                            _ => "Jugador"

                        };



                        assignedSeat = new Seat2v2

                        {

                            SeatIndex = freeSeat,

                            ConnectionId = callerId,

                            UserId = userId ?? "",

                            Name = playerName,

                            AvatarUrl = avatarUrl ?? "",

                            Team = team,

                            Role = role,

                            IsReady = true,

                            IsConnected = true

                        };

                        session.Seats.Add(assignedSeat);

                    }

                }



                // Si la sala ya tiene 4 jugadores y el cliente no pudo ser asignado a ningún asiento

                if (assignedSeat == null && session.Seats.Count >= 4)

                {

                    isRoomFull = true;

                    return;

                }



                // Verificar si se completaron los 4 jugadores conectados para iniciar la partida

                if (session.Seats.Count >= 4 && !session.GameStarted && !session.IsStarting && session.Seats.All(s => s.IsConnected))

                {

                    session.IsStarting = true;

                    session.GameStarted = true;

                    shouldStartGame = true;

                }

            }



            if (isRoomFull)

            {

                await Clients.Caller.SendAsync("RoomFull2v2", new { message = "La sala ya está completa con 4 jugadores." });

                return;

            }



            await Groups.AddToGroupAsync(callerId, roomKey);



            var roomState = new

            {

                roomName = session.RoomName,

                bet = session.Bet,

                seats = session.Seats.OrderBy(s => s.SeatIndex).ToList(),

                isFull = session.Seats.Count >= 4,

                gameStarted = session.GameStarted

            };



            await Clients.Group(roomKey).SendAsync("RoomUpdate2v2", roomState);



            // Si es reconexión durante partida en curso

            if (isReconnecting && assignedSeat != null)

            {

                await Clients.Group(roomKey).SendAsync("PlayerReconnectedNotice2v2", new

                {

                    seatIndex = assignedSeat.SeatIndex,

                    name = assignedSeat.Name,

                    message = $"✅ {assignedSeat.Name} se ha reconectado. ¡La partida continúa!"

                });



                var reconnectState = new

                {

                    roomName = session.RoomName,

                    mySeatIndex = assignedSeat.SeatIndex,

                    myRole = assignedSeat.Role,

                    myTeam = assignedSeat.Team,

                    initHand = session.CurrentInitHand,

                    bet = session.Bet,

                    starterPlayer = session.LeadPlayer,

                    seats = session.Seats.OrderBy(s => s.SeatIndex).ToList(),

                    pointsTeam1 = session.PointsTeam1,

                    pointsTeam2 = session.PointsTeam2,

                    tricksTeam1 = session.TricksTeam1,

                    tricksTeam2 = session.TricksTeam2,

                    currentStake = session.CurrentStake,

                    pendingStake = session.PendingStake,

                    stakeAskerSeat = session.StakeAskerSeat,

                    stakeAskerTeam = session.StakeAskerTeam,

                    lastStakeTeam = session.LastStakeTeam,

                    currentTurn = session.CurrentTurn,

                    currentTrick = session.CurrentTrick,

                    handPlayedCards = session.HandHistoryCards

                };

                await Clients.Caller.SendAsync("GameReconnectedState2v2", reconnectState);

                return;

            }



            // Si la partida ya fue iniciada previamente y no es reconexión

            if (session.GameStarted && !string.IsNullOrEmpty(session.CurrentInitHand))

            {

                var startedPayload = new

                {

                    roomName = session.RoomName,

                    initHand = session.CurrentInitHand,

                    starterPlayer = session.LeadPlayer,

                    bet = session.Bet,

                    seats = session.Seats.OrderBy(s => s.SeatIndex).ToList()

                };

                await Clients.Caller.SendAsync("GameStarted2v2", startedPayload);

            }

            else if (shouldStartGame)

            {

                await StartGame2v2Internal(roomKey);

            }

        }



        public async Task SwitchSeat2v2(string roomName, int targetSeat)

        {

            string callerId = Context.ConnectionId;

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();



            Room2v2Session? session;

            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session) || session.GameStarted) return;



                var mySeat = session.Seats.FirstOrDefault(s => s.ConnectionId == callerId);

                if (mySeat == null) return;



                if (targetSeat >= 0 && targetSeat <= 3 && !session.Seats.Any(s => s.SeatIndex == targetSeat))

                {

                    mySeat.SeatIndex = targetSeat;

                    mySeat.Team = (targetSeat == 0 || targetSeat == 2) ? 1 : 2;

                    mySeat.Role = targetSeat switch

                    {

                        0 => "Anfitrión",

                        1 => "Rival 1",

                        2 => "Compañero",

                        3 => "Rival 2",

                        _ => "Jugador"

                    };

                }

            }



            var roomState = new

            {

                roomName = session.RoomName,

                bet = session.Bet,

                seats = session.Seats.OrderBy(s => s.SeatIndex).ToList(),

                isFull = session.Seats.Count >= 4,

                gameStarted = session.GameStarted

            };

            await Clients.Group(roomKey).SendAsync("RoomUpdate2v2", roomState);

        }



        public async Task StartGame2v2(string roomName)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            await StartGame2v2Internal(roomKey);

        }



        public async Task RequestRevancha2v2(string roomName, int requesterSeat, string requesterName)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            GameLogger.Log(0, "RequestRevancha2v2", $"Sala: {roomKey}, Seat: {requesterSeat}, Nombre: {requesterName}");



            Room2v2Session? session;

            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session)) return;

            }



            int requesterTeam = (requesterSeat == 0 || requesterSeat == 2) ? 1 : 2;

            string reqName = !string.IsNullOrWhiteSpace(requesterName)

                ? requesterName

                : (session.Seats.FirstOrDefault(s => s.SeatIndex == requesterSeat)?.Name ?? "Un rival");



            await Clients.Group(roomKey).SendAsync("RevanchaRequested2v2", new

            {

                roomName = session.RoomName,

                requesterSeat = requesterSeat,

                requesterName = reqName,

                requesterTeam = requesterTeam

            });

        }



        public async Task AnswerRevancha2v2(string roomName, int responderSeat, string responderName, bool accepted)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            GameLogger.Log(0, "AnswerRevancha2v2", $"Sala: {roomKey}, Seat: {responderSeat}, Aceptado: {accepted}");



            Room2v2Session? session;

            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session)) return;

            }



            string respName = !string.IsNullOrWhiteSpace(responderName)

                ? responderName

                : (session.Seats.FirstOrDefault(s => s.SeatIndex == responderSeat)?.Name ?? "Un jugador");



            if (!accepted)

            {

                await Clients.Group(roomKey).SendAsync("RevanchaRejected2v2", new

                {

                    roomName = session.RoomName,

                    responderSeat = responderSeat,

                    responderName = respName

                });

                return;

            }



            await Clients.Group(roomKey).SendAsync("RevanchaAccepted2v2", new

            {

                roomName = session.RoomName,

                responderSeat = responderSeat,

                responderName = respName

            });



            await StartGame2v2Internal(roomKey);

        }



        private async Task StartGame2v2Internal(string roomKey)

        {

            Room2v2Session? session;

            string initHand = "";

            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session) || session.Seats.Count < 4) return;

                session.GameStarted = true;

                session.IsStarting = false;

                session.HasPaidOut = false;

                foreach (var st in session.Seats) st.HasRecordedMatch = false;

                session.PointsTeam1 = 0;

                session.PointsTeam2 = 0;

                session.TricksTeam1 = 0;

                session.TricksTeam2 = 0;

                session.CurrentStake = 1;

                session.PendingStake = 0;

                session.StakeAskerSeat = -1;

                session.StakeAskerTeam = 0;

                session.LastStakeTeam = 0;

                session.CurrentTurn = 0;

                session.LeadPlayer = 0;

                session.LastTurnStartedAt = DateTime.UtcNow;

                session.CurrentTrick.Clear();

                session.HandHistoryCards.Clear();

                session.HandCount = 1;

                session.LastHandDealtAt = DateTime.UtcNow;

                session.LastHandStarter = 0;

                session.IsHandResolving = false;

                session.IsTumbaTeam1 = false;

                session.IsTumbaTeam2 = false;

                session.IsTumbaDeParaAtrasTeam1 = false;

                session.IsTumbaDeParaAtrasTeam2 = false;

                session.IsTumbaDecisionPending = false;



                // Barajar 12 cartas para los 4 jugadores + 1 Vida

                SpanishCards deck = new SpanishCards();

                deck.RandomCards();

                List<Card> c0 = new List<Card>();

                List<Card> c1 = new List<Card>();

                List<Card> c2 = new List<Card>();

                List<Card> c3 = new List<Card>();

                for (int r = 0; r < 3; r++)

                {

                    c0.Add(deck.OutCard());

                    c1.Add(deck.OutCard());

                    c2.Add(deck.OutCard());

                    c3.Add(deck.OutCard());

                }

                Card life = deck.OutCard();



                List<string> parts = new List<string>();

                foreach (var c in c0) parts.Add(c.Id.ToString("D2"));

                foreach (var c in c1) parts.Add(c.Id.ToString("D2"));

                foreach (var c in c2) parts.Add(c.Id.ToString("D2"));

                foreach (var c in c3) parts.Add(c.Id.ToString("D2"));

                parts.Add(life.Id.ToString("D2"));



                initHand = string.Join("-", parts);

                session.CurrentInitHand = initHand;

            }



            var payload = new

            {

                roomName = session.RoomName,

                initHand = initHand,

                starterPlayer = 0, // Inicia Seat 0 (Anfitrión)

                bet = session.Bet,

                seats = session.Seats.OrderBy(s => s.SeatIndex).ToList(),

                pointsTeam1 = session.PointsTeam1,

                pointsTeam2 = session.PointsTeam2,

                isTumbaTeam1 = false,

                isTumbaTeam2 = false,

                isTumbaDeParaAtrasTeam1 = false,

                isTumbaDeParaAtrasTeam2 = false

            };



            if (_staticHubContext != null)

            {

                await _staticHubContext.Clients.Group(roomKey).SendAsync("GameStarted2v2", payload);

            }

            else

            {

                await Clients.Group(roomKey).SendAsync("GameStarted2v2", payload);

            }

        }



        public static async Task DealNewHand2v2Static(string roomName, int starterPlayer)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            Room2v2Session? session;

            string initHand = "";



            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session)) return;

                // Evitar repartir duplicado si múltiples llamadas ocurren en menos de 2s

                if ((DateTime.UtcNow - session.LastHandDealtAt).TotalMilliseconds < 2000)

                {

                    return;

                }

                session.LastHandDealtAt = DateTime.UtcNow;



                session.TricksTeam1 = 0;

                session.TricksTeam2 = 0;

                session.CurrentStake = 1;

                session.PendingStake = 0;

                session.StakeAskerSeat = -1;

                session.StakeAskerTeam = 0;

                session.LastStakeTeam = 0;

                session.LeadPlayer = starterPlayer;

                session.CurrentTurn = starterPlayer;

                session.LastHandStarter = starterPlayer;

                session.LastTurnStartedAt = DateTime.UtcNow;

                session.IsHandResolving = false;

                session.CurrentTrick.Clear();

                session.HandHistoryCards.Clear();

                session.HandCount++;



                // Actualizar estado oficial de Tumba antes de iniciar la mano.

                // En El Obligado (ambos en Tumba) la mano es obligatoria y no hay decisión de pasar.

                session.UpdateTumbaStatus();

                session.IsTumbaDecisionPending = (session.IsTumbaTeam1 ^ session.IsTumbaTeam2);



                SpanishCards deck = new SpanishCards();

                deck.RandomCards();

                List<Card> c0 = new List<Card>();

                List<Card> c1 = new List<Card>();

                List<Card> c2 = new List<Card>();

                List<Card> c3 = new List<Card>();

                for (int r = 0; r < 3; r++)

                {

                    c0.Add(deck.OutCard());

                    c1.Add(deck.OutCard());

                    c2.Add(deck.OutCard());

                    c3.Add(deck.OutCard());

                }

                Card life = deck.OutCard();



                List<string> parts = new List<string>();

                foreach (var c in c0) parts.Add(c.Id.ToString("D2"));

                foreach (var c in c1) parts.Add(c.Id.ToString("D2"));

                foreach (var c in c2) parts.Add(c.Id.ToString("D2"));

                foreach (var c in c3) parts.Add(c.Id.ToString("D2"));

                parts.Add(life.Id.ToString("D2"));



                initHand = string.Join("-", parts);

                session.CurrentInitHand = initHand;

            }



            var payload = new

            {

                roomName = session.RoomName,

                initHand = initHand,

                starterPlayer = starterPlayer,

                pointsTeam1 = session.PointsTeam1,

                pointsTeam2 = session.PointsTeam2,

                isTumbaTeam1 = session.IsTumbaTeam1,

                isTumbaTeam2 = session.IsTumbaTeam2,

                isTumbaDeParaAtrasTeam1 = session.IsTumbaDeParaAtrasTeam1,

                isTumbaDeParaAtrasTeam2 = session.IsTumbaDeParaAtrasTeam2

            };



            if (_staticHubContext != null)

            {

                Console.WriteLine($"[DealNewHand2v2] Enviando NewHandDealt2v2 a sala '{roomKey}', starter={starterPlayer}, mano={session.HandCount}");

                await _staticHubContext.Clients.Group(roomKey).SendAsync("NewHandDealt2v2", payload);

            }

            else

            {

                Console.WriteLine($"[DealNewHand2v2 WARN] _staticHubContext es null para sala '{roomKey}'");

            }

        }



        public async Task DealNewHand2v2(string roomName, int starterPlayer)

        {

            await DealNewHand2v2Static(roomName, starterPlayer);

        }



        public async Task RequestNewHand2v2(string roomName)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            Room2v2Session? session;

            int nextStarter = 0;

            bool shouldDeal = false;

            bool shouldRebroadcast = false;



            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session)) return;

                if (!session.GameStarted) return;

                if (session.IsGameOver) return;



                // Si la mano concluyó y está en resolución, o si todos jugaron sus cartas y no hay bazas activas

                if (session.IsHandResolving || (session.CurrentTrick.Count == 0 && session.HandHistoryCards.Count >= 8))

                {

                    nextStarter = (session.LastHandStarter + 1) % 4;

                    shouldDeal = true;

                }

                else if (session.HandHistoryCards.Count == 0 && !string.IsNullOrEmpty(session.CurrentInitHand))

                {

                    // La mano ya fue repartida recientemente, retransmitir al cliente que pudo perderla

                    shouldRebroadcast = true;

                }

            }



            if (shouldDeal)

            {

                Console.WriteLine($"[RequestNewHand2v2] Forzando reparto de nueva mano para sala '{roomKey}', starter={nextStarter}");

                await DealNewHand2v2Static(roomKey, nextStarter);

            }

            else if (shouldRebroadcast && session != null)

            {

                Console.WriteLine($"[RequestNewHand2v2] Reenviando NewHandDealt2v2 a sala '{roomKey}'");

                var payload = new

                {

                    roomName = session.RoomName,

                    initHand = session.CurrentInitHand,

                    starterPlayer = session.LastHandStarter,

                    pointsTeam1 = session.PointsTeam1,

                    pointsTeam2 = session.PointsTeam2,

                    isTumbaTeam1 = session.IsTumbaTeam1,

                    isTumbaTeam2 = session.IsTumbaTeam2,

                    isTumbaDeParaAtrasTeam1 = session.IsTumbaDeParaAtrasTeam1,

                    isTumbaDeParaAtrasTeam2 = session.IsTumbaDeParaAtrasTeam2

                };

                if (_staticHubContext != null)

                {

                    await _staticHubContext.Clients.Group(roomKey).SendAsync("NewHandDealt2v2", payload);

                }

            }

        }



        public static async Task PlayCard2v2Static(string roomName, int seatIndex, int cardId)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            Room2v2Session? session;

            bool trickCompleted = false;

            int bestCardId = 0;

            int bestSeat = 0;

            int winningTeam = 0;

            int t1Tricks = 0;

            int t2Tricks = 0;

            int pT1 = 0;

            int pT2 = 0;

            bool handCompleted = false;

            int handWinningTeam = 0;

            bool isGameOver = false;

            int winningTeamOfMatch = 0;

            int fallenInTumbaTeam = 0;

            bool isCogida2v2 = false;

            int cogidaTeam = 0;



            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session)) return;

                if (!session.GameStarted) return;

                if (seatIndex < 0 || seatIndex > 3) return;

                // Bloquear jugar cartas mientras hay un cante pendiente de respuesta, la mano está resolviendo o la partida terminó

                if (session.PendingStake > 0 || session.IsGameOver || session.IsHandResolving) return;

                // Validar que sea el turno de este asiento

                if (session.CurrentTurn != seatIndex) return;

                // Evitar que el mismo jugador juegue dos cartas en la misma baza

                if (session.CurrentTrick.Any(p => p.SeatIndex == seatIndex)) return;

                // Evitar que se juegue una carta ya utilizada en esta mano

                if (session.HandHistoryCards.Any(p => p.CardId == cardId)) return;



                var playedDto = new PlayedCard2v2Dto { SeatIndex = seatIndex, CardId = cardId };

                session.CurrentTrick.Add(playedDto);

                session.HandHistoryCards.Add(playedDto);

                session.CurrentTurn = (seatIndex + 1) % 4;

                session.LastTurnStartedAt = DateTime.UtcNow;



                // Si se completaron las 4 cartas de la baza: resolución oficial de la baza en el servidor

                if (session.CurrentTrick.Count == 4)

                {

                    trickCompleted = true;

                    int leadCardId = session.CurrentTrick[0].CardId;

                    bestCardId = session.CurrentTrick[0].CardId;

                    bestSeat = session.CurrentTrick[0].SeatIndex;



                    // Extraer la carta de La Vida (último token de CurrentInitHand)

                    int lifeCardId = 0;

                    var tokens = session.CurrentInitHand.Split('-');

                    if (tokens.Length > 0)

                    {

                        int.TryParse(tokens[tokens.Length - 1], out lifeCardId);

                    }



                    for (int i = 1; i < session.CurrentTrick.Count; i++)

                    {

                        int candCardId = session.CurrentTrick[i].CardId;

                        int candSeat = session.CurrentTrick[i].SeatIndex;



                        if (GamePlayTwoVsTwo.DoesCandidateBeatBest(bestCardId, candCardId, leadCardId, lifeCardId))

                        {

                            bestCardId = candCardId;

                            bestSeat = candSeat;

                        }

                    }



                    winningTeam = (bestSeat == 0 || bestSeat == 2) ? 1 : 2;

                    if (winningTeam == 1) session.TricksTeam1++;

                    else session.TricksTeam2++;



                    t1Tricks = session.TricksTeam1;

                    t2Tricks = session.TricksTeam2;



                    // Verificación de La Cogía (10 de Oro matado con 1 de Oro de equipo rival)

                    bool wasInTumbaT1 = session.IsTumbaTeam1;

                    bool wasInTumbaT2 = session.IsTumbaTeam2;



                    // En tumba la cogía NO vale (innecesario adquirir 3 puntos)

                    bool isTumba2v2 = wasInTumbaT1 || wasInTumbaT2 ||

                                      session.PointsTeam1 >= 9 || session.PointsTeam2 >= 9 ||

                                      (session.IsTumbaDeParaAtrasTeam1 && session.PointsTeam1 == 8) ||

                                      (session.IsTumbaDeParaAtrasTeam2 && session.PointsTeam2 == 8);



                    int tenGoldIdx = session.CurrentTrick.FindIndex(p => p.CardId == 7);

                    int oneGoldIdx = session.CurrentTrick.FindIndex(p => p.CardId == 0);

                    if (!isTumba2v2 && tenGoldIdx != -1 && oneGoldIdx != -1)

                    {

                        int tenSeat = session.CurrentTrick[tenGoldIdx].SeatIndex;

                        int oneSeat = session.CurrentTrick[oneGoldIdx].SeatIndex;

                        int tenTeam = (tenSeat == 0 || tenSeat == 2) ? 1 : 2;

                        int oneTeam = (oneSeat == 0 || oneSeat == 2) ? 1 : 2;

                        if (tenTeam != oneTeam)

                        {

                            isCogida2v2 = true;

                            cogidaTeam = oneTeam; // El equipo que tiene el 1 de Oro siempre gana La Cogía

                            // Topar puntos de Cogía en 9 (no se puede pasar a 10 sin Tumba)

                            if (cogidaTeam == 1) session.PointsTeam1 = Math.Min(9, session.PointsTeam1 + 3);

                            else session.PointsTeam2 = Math.Min(9, session.PointsTeam2 + 3);

                            Console.WriteLine($"[La Cogia 2v2] ¡Equipo {cogidaTeam} se acredita +3 piedras por La Cogía! (Puntos actuales: T1={session.PointsTeam1}, T2={session.PointsTeam2})");

                        }

                    }



                    session.LeadPlayer = bestSeat;

                    session.CurrentTurn = bestSeat;

                    session.LastTurnStartedAt = DateTime.UtcNow;

                    session.CurrentTrick.Clear();



                    // Comprobar si concluyó la mano (2 bazas ganadas o 3 jugadas)

                    if (session.TricksTeam1 >= 2 || session.TricksTeam2 >= 2 || (session.TricksTeam1 + session.TricksTeam2 >= 3))

                    {

                        handCompleted = true;

                        session.IsHandResolving = true;

                        handWinningTeam = session.TricksTeam1 > session.TricksTeam2 ? 1 : 2;



                        int oldT1 = session.PointsTeam1;

                        int oldT2 = session.PointsTeam2;



                        bool isObligado = wasInTumbaT1 && wasInTumbaT2;



                        if (isObligado)

                        {

                            isGameOver = true;

                            winningTeamOfMatch = handWinningTeam;

                        }

                        else if (wasInTumbaT1)

                        {

                            if (handWinningTeam == 1)

                            {

                                // Equipo 1 estaba en Tumba y ganó la mano -> Gana la partida (Tumba completada)

                                isGameOver = true;

                                winningTeamOfMatch = 1;

                            }

                            else

                            {

                                // Equipo 1 estaba en Tumba y perdió la mano: Cae en Tumba (-3 pts para él, +3 para Equipo 2)

                                fallenInTumbaTeam = 1;

                                session.PointsTeam1 = Math.Max(0, session.PointsTeam1 - 3);

                                session.PointsTeam2 += 3;

                                session.UpdateTumbaStatus(oldT1, oldT2);

                            }

                        }

                        else if (wasInTumbaT2)

                        {

                            if (handWinningTeam == 2)

                            {

                                // Equipo 2 estaba en Tumba y ganó la mano -> Gana la partida (Tumba completada)

                                isGameOver = true;

                                winningTeamOfMatch = 2;

                            }

                            else

                            {

                                // Equipo 2 estaba en Tumba y perdió la mano: Cae en Tumba (-3 pts para él, +3 para Equipo 1)

                                fallenInTumbaTeam = 2;

                                session.PointsTeam2 = Math.Max(0, session.PointsTeam2 - 3);

                                session.PointsTeam1 += 3;

                                session.UpdateTumbaStatus(oldT1, oldT2);

                            }

                        }

                        else

                        {

                            // Mano normal: suma valor de la apuesta stake sin topes artificiales.

                            // Si llega a >= 9 piedras, entra en La Tumba para la siguiente mano.

                            int stake = session.CurrentStake > 0 ? session.CurrentStake : 1;

                            if (handWinningTeam == 1)

                            {

                                session.PointsTeam1 += stake;

                            }

                            else

                            {

                                session.PointsTeam2 += stake;

                            }

                            session.UpdateTumbaStatus(oldT1, oldT2);

                        }



                        if (isGameOver)

                        {

                            session.IsGameOver = true;

                            session.WinningTeam = winningTeamOfMatch;

                        }

                    }



                    pT1 = session.PointsTeam1;

                    pT2 = session.PointsTeam2;

                }

            }



            var hub = _staticHubContext;

            if (hub == null) return;



            // Notificar a todos que se jugó la carta

            await hub.Clients.Group(roomKey).SendAsync("CardPlayed2v2", new

            {

                seatIndex,

                cardId

            });



            if (trickCompleted)

            {

                await hub.Clients.Group(roomKey).SendAsync("TrickFinished2v2", new

                {

                    winningSeat = bestSeat,

                    winningTeam = winningTeam,

                    winningCardId = bestCardId,

                    tricksTeam1 = t1Tricks,

                    tricksTeam2 = t2Tricks,

                    pointsTeam1 = pT1,

                    pointsTeam2 = pT2,

                    isCogida = isCogida2v2,

                    cogidaTeam = cogidaTeam,

                    isGameOver = isGameOver,

                    winningTeamOfMatch = winningTeamOfMatch

                });



                if (handCompleted && session != null)

                {

                    await hub.Clients.Group(roomKey).SendAsync("HandFinished2v2", new

                    {

                        handWinningTeam,

                        pointsTeam1 = pT1,

                        pointsTeam2 = pT2,

                        isTumbaTeam1 = session.IsTumbaTeam1,

                        isTumbaTeam2 = session.IsTumbaTeam2,

                        isTumbaDeParaAtrasTeam1 = session.IsTumbaDeParaAtrasTeam1,

                        isTumbaDeParaAtrasTeam2 = session.IsTumbaDeParaAtrasTeam2,

                        fallenInTumbaTeam,

                        isGameOver,

                        winningTeamOfMatch,

                        message = fallenInTumbaTeam > 0

                            ? $"¡El Equipo {(fallenInTumbaTeam == 1 ? "Azul" : "Rojo")} cayó en Tumba (-3 piedras para ellos, +3 para el rival)!"

                            : (isGameOver ? $"¡El Equipo {(winningTeamOfMatch == 1 ? "Azul" : "Rojo")} ha ganado la partida!" : "")

                    });



                    if (isGameOver)

                    {

                        _ = Task.Run(async () =>

                        {

                            try

                            {

                                await ProcessMatchPayout2v2Static(roomKey, session, winningTeamOfMatch, "Victoria 2 vs 2 por límite de puntos");

                            }

                            catch (Exception ex)

                            {

                                Console.WriteLine($"[ProcessMatchPayout2v2 PlayCard Error]: {ex}");

                            }

                        });

                    }

                    else

                    {

                        int nextStarter = (session.LastHandStarter + 1) % 4;

                        _ = Task.Run(async () =>

                        {

                            try

                            {

                                await Task.Delay(4000);

                                await DealNewHand2v2Static(roomKey, nextStarter);

                            }

                            catch (Exception ex)

                            {

                                Console.WriteLine($"[DealNewHand2v2 PlayCard Error]: {ex}");

                            }

                        });

                    }

                }

            }

        }



        public async Task PlayCard2v2(string roomName, int seatIndex, int cardId)

        {

            await PlayCard2v2Static(roomName, seatIndex, cardId);

        }



        public static async Task AutoPlayTurn2v2Static(string roomName, int seatIndex)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            int cardToPlay = -1;



            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out var session)) return;

                if (!session.GameStarted || session.IsGameOver || session.IsHandResolving) return;

                if (session.CurrentTurn != seatIndex) return;

                if (session.CurrentTrick.Any(p => p.SeatIndex == seatIndex)) return;



                var parts = session.CurrentInitHand.Split('-');

                if (parts.Length < 13) return;



                int lifeCardId = 0;

                int.TryParse(parts[12], out lifeCardId);



                List<int> originalCards = new List<int>();

                for (int i = 0; i < 3; i++)

                {

                    if (int.TryParse(parts[seatIndex * 3 + i], out int cId))

                    {

                        originalCards.Add(cId);

                    }

                }



                var playedBySeat = session.HandHistoryCards.Where(p => p.SeatIndex == seatIndex).Select(p => p.CardId).ToHashSet();

                var remaining = originalCards.Where(c => !playedBySeat.Contains(c)).ToList();



                if (remaining.Count == 0) return;



                // Regla del Pelao: si salieron con triunfo en la baza actual

                if (session.CurrentTrick.Count > 0)

                {

                    int leadCardId = session.CurrentTrick[0].CardId;

                    bool isLeadTrump = GamePlayOneVsOne.EvaluateCard(leadCardId, lifeCardId) >= 11;

                    bool hasTrump = remaining.Any(c => GamePlayOneVsOne.EvaluateCard(c, lifeCardId) >= 11);

                    bool isFirstBaza = remaining.Count == 3;

                    bool hasCincoDeOro = remaining.Contains(4);

                    int trumpsCount = remaining.Count(c => GamePlayOneVsOne.EvaluateCard(c, lifeCardId) >= 11);

                    bool canDenyCinco = isFirstBaza && hasCincoDeOro && trumpsCount == 1;



                    if (isLeadTrump && hasTrump && !canDenyCinco)

                    {

                        var trumpCard = remaining.FirstOrDefault(c => GamePlayOneVsOne.EvaluateCard(c, lifeCardId) >= 11);

                        cardToPlay = trumpCard;

                    }

                }



                if (cardToPlay == -1)

                {

                    cardToPlay = remaining[0];

                }

            }



            if (cardToPlay >= 0 && _staticHubContext != null)

            {

                Console.WriteLine($"[AutoPlayTurn2v2] Auto-jugando carta {cardToPlay} para asiento {seatIndex} en sala '{roomKey}'");

                await PlayCard2v2Static(roomKey, seatIndex, cardToPlay);

            }

        }



        public async Task AutoPlayTurn2v2(string roomName, int seatIndex)

        {

            await AutoPlayTurn2v2Static(roomName, seatIndex);

        }



        public async Task PedirStake2v2(string roomName, int seatIndex, int nextStake)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            Room2v2Session? session;

            int askerTeam = (seatIndex == 0 || seatIndex == 2) ? 1 : 2;



            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session)) return;

                if (!session.GameStarted) return;

                // Si ya hay un cante pendiente de respuesta, ignorar para evitar solapamientos

                if (session.PendingStake > 0) return;

                // En Tumba no se permite pedir (si algún equipo tiene 9 o más piedras o está en tumba de para atrás)

                if (session.PointsTeam1 >= 9 || session.PointsTeam2 >= 9 ||

                    session.IsTumbaTeam1 || session.IsTumbaTeam2 ||

                    (session.IsTumbaDeParaAtrasTeam1 && session.PointsTeam1 == 8) ||

                    (session.IsTumbaDeParaAtrasTeam2 && session.PointsTeam2 == 8)) return;

                // No se puede pedir más allá de 9

                if (session.CurrentStake >= 9) return;

                // El equipo que cantó el último aumento no puede auto-aumentar

                if (session.LastStakeTeam == askerTeam && session.CurrentStake > 1) return;



                // Validar secuencia obligatoria de apuestas de Pericón: 1 -> 3 -> 6 -> 9

                int expectedNextStake = session.CurrentStake == 1 ? 3 : (session.CurrentStake == 3 ? 6 : 9);

                if (nextStake != expectedNextStake) return;



                session.PendingStake = nextStake;

                session.StakeAskerSeat = seatIndex;

                session.StakeAskerTeam = askerTeam;

            }



            await Clients.Group(roomKey).SendAsync("StakeAsked2v2", new

            {

                seatIndex,

                nextStake

            });

        }



        public async Task AnswerStake2v2(string roomName, int seatIndex, bool accepted)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            Room2v2Session? session;

            int askerTeam = 0;

            int reward = 0;

            int finalStake = 1;

            bool wasPending = false;

            bool isGameOver = false;

            int winningTeamOfMatch = 0;



            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session)) return;

                // Si ya no está pendiente (porque el compañero ya respondió), ignorar

                if (session.PendingStake == 0) return;



                int responderTeam = (seatIndex == 0 || seatIndex == 2) ? 1 : 2;

                // Solo el equipo rival al que pidió puede responder

                if (responderTeam == session.StakeAskerTeam) return;



                wasPending = true;

                askerTeam = session.StakeAskerTeam;



                if (accepted)

                {

                    session.CurrentStake = session.PendingStake;

                    session.LastStakeTeam = askerTeam;

                    finalStake = session.CurrentStake;

                    session.PendingStake = 0;

                    session.StakeAskerSeat = -1;

                }

                else

                {

                    // "NO QUIERO": El equipo retador gana la mano inmediatamente

                    // El valor ganado es la apuesta previa que ya estaba aceptada

                    reward = session.CurrentStake == 1 ? 1 : (session.CurrentStake == 3 ? 3 : 6);

                    int oldT1 = session.PointsTeam1;

                    int oldT2 = session.PointsTeam2;

                    if (askerTeam == 1)

                    {

                        session.PointsTeam1 += reward;

                    }

                    else

                    {

                        session.PointsTeam2 += reward;

                    }

                    session.UpdateTumbaStatus(oldT1, oldT2);



                    finalStake = session.CurrentStake;

                    session.PendingStake = 0;

                    session.StakeAskerSeat = -1;

                    session.LastStakeTeam = 0;



                    // Limpiar bazas de la mano actual en el servidor

                    session.CurrentTrick.Clear();

                    session.TricksTeam1 = 0;

                    session.TricksTeam2 = 0;

                    session.CurrentStake = 1;

                }

            }



            if (!wasPending) return;



            await Clients.Group(roomKey).SendAsync("StakeAnswered2v2", new

            {

                seatIndex,

                accepted,

                currentStake = finalStake,

                challengerTeam = askerTeam,

                reward,

                pointsTeam1 = session.PointsTeam1,

                pointsTeam2 = session.PointsTeam2,

                isTumbaTeam1 = session.IsTumbaTeam1,

                isTumbaTeam2 = session.IsTumbaTeam2,

                isTumbaDeParaAtrasTeam1 = session.IsTumbaDeParaAtrasTeam1,

                isTumbaDeParaAtrasTeam2 = session.IsTumbaDeParaAtrasTeam2,

                isGameOver,

                winningTeamOfMatch

            });



            if (reward > 0 && isGameOver && session != null)

            {

                _ = Task.Run(async () =>

                {

                    try

                    {

                        await ProcessMatchPayout2v2Static(roomKey, session, winningTeamOfMatch, "Victoria 2 vs 2 por rechazo de cante");

                    }

                    catch (Exception ex)

                    {

                        Console.WriteLine($"[ProcessMatchPayout2v2 AnswerStake Error]: {ex}");

                    }

                });

            }

            else if (reward > 0 && !isGameOver && session != null)

            {

                int nextStarter = (session.LastHandStarter + 1) % 4;

                _ = Task.Run(async () =>

                {

                    try

                    {

                        await Task.Delay(3000);

                        await DealNewHand2v2Static(roomKey, nextStarter);

                    }

                    catch (Exception ex)

                    {

                        Console.WriteLine($"[DealNewHand2v2 AnswerStake Error]: {ex}");

                    }

                });

            }

        }



        public async Task PassTumba2v2(string roomName, int seatIndex)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            Room2v2Session? session;

            int passingTeam = (seatIndex == 0 || seatIndex == 2) ? 1 : 2;

            int oldT1 = 0, oldT2 = 0;



            lock (rooms2v2Lock)

            {

                if (!rooms2v2.TryGetValue(roomKey, out session)) return;

                // Descartar llamadas dobles si ambos compañeros presionan pasar

                if (!session.IsTumbaDecisionPending) return;

                session.IsTumbaDecisionPending = false;



                oldT1 = session.PointsTeam1;

                oldT2 = session.PointsTeam2;



                if (passingTeam == 1)

                {

                    session.PointsTeam1 = Math.Max(0, session.PointsTeam1 - 1);

                    session.PointsTeam2 += 1;

                }

                else

                {

                    session.PointsTeam2 = Math.Max(0, session.PointsTeam2 - 1);

                    session.PointsTeam1 += 1;

                }



                session.UpdateTumbaStatus(oldT1, oldT2);

            }



            await Clients.Group(roomKey).SendAsync("TumbaPassedNotice2v2", new

            {

                seatIndex,

                passingTeam,

                pointsTeam1 = session.PointsTeam1,

                pointsTeam2 = session.PointsTeam2,

                isTumbaTeam1 = session.IsTumbaTeam1,

                isTumbaTeam2 = session.IsTumbaTeam2,

                isTumbaDeParaAtrasTeam1 = session.IsTumbaDeParaAtrasTeam1,

                isTumbaDeParaAtrasTeam2 = session.IsTumbaDeParaAtrasTeam2,

                isGameOver = false,

                winningTeam = 0,

                message = $"El Equipo {(passingTeam == 1 ? "Azul" : "Rojo")} pasó en Tumba (-1 piedra para ellos, +1 para el rival)."

            });



            int nextStarter = (session.LastHandStarter + 1) % 4;

            _ = Task.Run(async () =>

            {

                try

                {

                    await Task.Delay(2500);

                    await DealNewHand2v2Static(roomKey, nextStarter);

                }

                catch (Exception ex)

                {

                    Console.WriteLine($"[DealNewHand2v2 PassTumba Error]: {ex}");

                }

            });

        }



        public async Task AcceptTumba2v2(string roomName, int seatIndex)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            int acceptingTeam = (seatIndex == 0 || seatIndex == 2) ? 1 : 2;

            int curTurn = 0;



            lock (rooms2v2Lock)

            {

                if (rooms2v2.TryGetValue(roomKey, out var session))

                {

                    session.IsTumbaDecisionPending = false;

                    session.LastTurnStartedAt = DateTime.UtcNow;

                    curTurn = session.CurrentTurn;

                }

            }



            await Clients.Group(roomKey).SendAsync("TumbaAcceptedNotice2v2", new

            {

                seatIndex,

                acceptingTeam,

                currentTurn = curTurn,

                message = $"El Equipo {(acceptingTeam == 1 ? "Azul" : "Rojo")} aceptó jugar la mano en Tumba."

            });

        }



        public Task UpdatePoints2v2(string roomName, int pointsT1, int pointsT2)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            lock (rooms2v2Lock)

            {

                if (rooms2v2.TryGetValue(roomKey, out var session))
                {
                    bool isSeatedPlayer = session.Seats.Any(s => s.ConnectionId == Context.ConnectionId);
                    if (isSeatedPlayer)
                    {
                        int clampedT1 = Math.Clamp(pointsT1, 0, 12);
                        int clampedT2 = Math.Clamp(pointsT2, 0, 12);
                        if (clampedT1 - session.PointsTeam1 <= 6 && clampedT2 - session.PointsTeam2 <= 6)
                        {
                            session.PointsTeam1 = clampedT1;
                            session.PointsTeam2 = clampedT2;
                        }
                    }
                }

            }

            return Task.CompletedTask;

        }



        public async Task LeaveRoom2v2(string roomName)

        {

            string callerId = Context.ConnectionId;

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();



            Room2v2Session? session = null;

            lock (rooms2v2Lock)

            {

                if (rooms2v2.TryGetValue(roomKey, out session))

                {

                    if (session.GameStarted)

                    {

                        var seat = session.Seats.FirstOrDefault(s => s.ConnectionId == callerId);

                        if (seat != null)

                        {

                            seat.IsConnected = false;

                            seat.DisconnectedAt = DateTime.UtcNow;

                        }

                    }

                    else

                    {

                        session.Seats.RemoveAll(s => s.ConnectionId == callerId);

                        if (session.Seats.Count == 0)

                        {

                            rooms2v2.Remove(roomKey);

                        }

                    }

                }

            }



            await Groups.RemoveFromGroupAsync(callerId, roomKey);



            if (session != null && session.Seats.Count > 0)

            {

                var roomState = new

                {

                    roomName = session.RoomName,

                    bet = session.Bet,

                    seats = session.Seats.OrderBy(s => s.SeatIndex).ToList(),

                    isFull = session.Seats.Count >= 4,

                    gameStarted = session.GameStarted

                };

            }

        }



        public async Task SendVoiceSignal2v2(string roomName, int fromSeat, int toSeat, string signalData)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            if (string.IsNullOrEmpty(roomKey)) return;



            if (toSeat >= 0 && toSeat <= 3)

            {

                string? targetConnId = null;

                lock (rooms2v2Lock)

                {

                    if (rooms2v2.TryGetValue(roomKey, out var session))

                    {

                        var seat = session.Seats.FirstOrDefault(s => s.SeatIndex == toSeat && s.IsConnected);

                        targetConnId = seat?.ConnectionId;

                    }

                }



                if (string.IsNullOrEmpty(targetConnId))

                {

                    lock (rooms1v1Lock)

                    {

                        if (rooms1v1.TryGetValue(roomKey, out var session1))

                        {

                            var seat = session1.Seats.FirstOrDefault(s => s.SeatIndex == toSeat && s.IsConnected);

                            targetConnId = seat?.ConnectionId;

                        }

                    }

                }



                if (!string.IsNullOrEmpty(targetConnId))

                {

                    await Clients.Client(targetConnId).SendAsync("VoiceSignalReceived2v2", fromSeat, toSeat, signalData);

                    return;

                }

            }



            await Clients.OthersInGroup(roomKey).SendAsync("VoiceSignalReceived2v2", fromSeat, toSeat, signalData);

        }



        public async Task BroadcastVoiceState2v2(string roomName, int seatIndex, bool isSpeaking, bool isMuted)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            if (string.IsNullOrEmpty(roomKey)) return;

            await Clients.OthersInGroup(roomKey).SendAsync("VoiceStateUpdated2v2", seatIndex, isSpeaking, isMuted);

        }



        public async Task SendVoiceChunk2v2(string roomName, int fromSeat, int toSeat, string base64Data)

        {

            string roomKey = (roomName ?? "").Trim().ToLowerInvariant();

            if (string.IsNullOrEmpty(roomKey) || string.IsNullOrEmpty(base64Data)) return;



            if (toSeat >= 0 && toSeat <= 3)

            {

                string? targetConnId = null;

                lock (rooms2v2Lock)

                {

                    if (rooms2v2.TryGetValue(roomKey, out var session))

                    {

                        var seat = session.Seats.FirstOrDefault(s => s.SeatIndex == toSeat && s.IsConnected);

                        targetConnId = seat?.ConnectionId;

                    }

                }



                if (string.IsNullOrEmpty(targetConnId))

                {

                    lock (rooms1v1Lock)

                    {

                        if (rooms1v1.TryGetValue(roomKey, out var session1))

                        {

                            var seat = session1.Seats.FirstOrDefault(s => s.SeatIndex == toSeat && s.IsConnected);

                            targetConnId = seat?.ConnectionId;

                        }

                    }

                }



                if (!string.IsNullOrEmpty(targetConnId))

                {

                    await Clients.Client(targetConnId).SendAsync("VoiceChunkReceived2v2", fromSeat, toSeat, base64Data);

                    return;

                }

            }



            await Clients.OthersInGroup(roomKey).SendAsync("VoiceChunkReceived2v2", fromSeat, toSeat, base64Data);

        }



        public override async Task OnDisconnectedAsync(Exception? exception)

        {

            string callerId = Context.ConnectionId;

            lock (users)

            {

                users.RemoveAll(u => u.Id == callerId);

            }



            lock (queueLock)

            {

                matchmakingQueue.RemoveAll(q => q.ConnectionId == callerId);

            }



            lock (solitaireLock)

            {

                solitaireSessions.Remove(callerId);

            }



            // Notificar desconexión inmediata al oponente en partidas 1 vs 1 activas

            lock (games)

            {

                for (int i = 0; i < games.Count; i++)

                {

                    var g = games[i];

                    if (g.IsActive && (g.IdPOne == callerId || g.IdPTwo == callerId))

                    {

                        if (g.IdPOne == callerId) g.P1DisconnectedAt = DateTime.UtcNow;

                        if (g.IdPTwo == callerId) g.P2DisconnectedAt = DateTime.UtcNow;



                        string oppId = (g.IdPOne == callerId) ? g.IdPTwo : g.IdPOne;

                        string discName = (g.IdPOne == callerId) ? g.NamePOne : g.NamePTwo;



                        if (!string.IsNullOrEmpty(oppId))

                        {

                            _ = Clients.Client(oppId).SendAsync("OpponentDisconnectedNotice1vs1", new

                            {

                                gameId = g.Id,

                                disconnectedPlayerName = discName,

                                disconnectedConnectionId = callerId

                            });

                        }

                    }

                }

            }



            // Desconexión en salas 1 vs 1

            List<(string key, Room1v1Session session, Seat2v2? disconnectedSeat)> affectedRooms1v1 = new();

            lock (rooms1v1Lock)

            {

                foreach (var kvp in rooms1v1)

                {

                    var seat = kvp.Value.Seats.FirstOrDefault(s => s.ConnectionId == callerId);

                    if (seat != null)

                    {

                        seat.IsConnected = false;

                        seat.DisconnectedAt = DateTime.UtcNow;

                        affectedRooms1v1.Add((kvp.Key, kvp.Value, seat));

                    }

                }

            }



            foreach (var (key, session, disconnectedSeat) in affectedRooms1v1)

            {

                var roomState = new

                {

                    roomName = session.RoomName,

                    bet = session.Bet,

                    seats = session.Seats.OrderBy(s => s.SeatIndex).ToList(),

                    mySeatIndex = -1,

                    isFull = session.Seats.Count >= 2,

                    gameStarted = session.GameStarted

                };

                await Clients.Group(key).SendAsync("RoomUpdate1v1", roomState);

            }



            // Desconexión en salas 2 vs 2

            List<(string key, Room2v2Session session, Seat2v2? disconnectedSeat)> affectedRooms = new();

            lock (rooms2v2Lock)

            {

                foreach (var kvp in rooms2v2)

                {

                    var seat = kvp.Value.Seats.FirstOrDefault(s => s.ConnectionId == callerId);

                    if (seat != null)

                    {

                        // NO remover inmediatamente el asiento, ni en partida ni en lobby!

                        // Los teléfonos móviles desconectan el websocket brevemente al cambiar de app (WhatsApp, compartir enlace) o bloquear pantalla.

                        // Mantener el asiento reservado y marcarlo como desconectado para permitir reconexión transparente.

                        seat.IsConnected = false;

                        seat.DisconnectedAt = DateTime.UtcNow;

                        affectedRooms.Add((kvp.Key, kvp.Value, seat));

                    }

                }

            }



            foreach (var (key, session, disconnectedSeat) in affectedRooms)

            {

                if (disconnectedSeat != null)

                {

                    await Clients.Group(key).SendAsync("PlayerDisconnectedNotice2v2", new

                    {

                        seatIndex = disconnectedSeat.SeatIndex,

                        name = disconnectedSeat.Name,

                        message = $"⚠️ {disconnectedSeat.Name} se ha desconectado. Esperando reconexión..."

                    });

                }



                var roomState = new

                {

                    roomName = session.RoomName,

                    bet = session.Bet,

                    seats = session.Seats.OrderBy(s => s.SeatIndex).ToList(),

                    isFull = session.Seats.Count >= 4,

                    gameStarted = session.GameStarted

                };

                await Clients.Group(key).SendAsync("RoomUpdate2v2", roomState);

            }



            await base.OnDisconnectedAsync(exception);

        }



    }

}

