using PericonAPI.Hubs;





namespace PericonAPI.Models

{

    public enum UserBotBalanceMode

    {

        Normal = 0,

        BalancedGradualEdge = 1, // Ritmo equilibrado 1-1 / 2-1 (antirachas: bot nunca gana 3 seguidas, casa gana gradualmente)

        DefendHouse = 2         // Usuario con alta ganancia (ej: Memo): la casa defiende discretamente

    }



    public enum MatchDramatizationPhase

    {

        BaitAndHope,    // 0 a 3 pts: Dejar sumar al humano para generar confianza

        CloseDuel,      // 3 a 5 pts: Duelo reñido y alternancia de bazas

        CriticalZone,   // 6 a 7 pts: Zona caliente y euforia

        LethalCloser    // 8 a 10 pts / Tumba: Cierre infranqueable garantizado de la banca

    }



    public class GamePlayOneVsOne

    {

        public int Id { get; set; }

        public SpanishCards Deck {  get; set; }

        public int PlayerOne { get; set; }

        public int PlayerTwo { get; set; }

        public string IdPOne { get; set; }

        public string IdPTwo { get; set; }

        public string NamePOne { get; set; } = string.Empty;

        public string NamePTwo { get; set; } = string.Empty;

        public string UserIdPOne { get; set; } = string.Empty;

        public string UserIdPTwo { get; set; } = string.Empty;

        public string EmailPOne { get; set; } = string.Empty;

        public string EmailPTwo { get; set; } = string.Empty;

        public int LastStakeAsker { get; set; } = 0; // 0 = ninguno, 1 = P1, 2 = P2

        public bool IsSolitaire { get; set; }

        public bool IsBotMatch { get; set; } = false;

        public int BotId { get; set; } = 0;

        public string BotDifficulty { get; set; } = "facil";

        public static double BotAdvantageProbability { get; set; } = 0.40;

        public static string BotDifficultyMode { get; set; } = "facil"; // "facil", "medio", "dificil"



        // Arbitraje de Revanchas 1vs1 (0 = ninguna, 1 = P1, 2 = P2)

        public int RematchRequestedBy { get; set; } = 0;

        public int BotRematchCount { get; set; } = 0;

        public DateTime? RematchRequestedAt { get; set; } = null;



        // Lista de usuarios VIP favorecidos con ventaja sutil exclusiva (Dianelith - ID 28, Bea - ID 44)

        public static HashSet<string> FavoredVipUsers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public static HashSet<int> FavoredVipUserIds { get; set; } = new();

        public static HashSet<string> FavoredVipEmails { get; set; } = new(StringComparer.OrdinalIgnoreCase);



        public static bool IsFavoredVipUser(int userId, string? username, string? userIdStr = null, string? email = null)

        {

            // Blindaje de Banca: Cero ventajas o cartas trucadas a favor de usuarios en código

            return false;

        }



        public static void AddFavoredVipUser(string username, int userId = 0, string? email = null)

        {

            if (!string.IsNullOrWhiteSpace(username))

                FavoredVipUsers.Add(username.Trim());

            if (userId > 0)

                FavoredVipUserIds.Add(userId);

            if (!string.IsNullOrWhiteSpace(email))

                FavoredVipEmails.Add(email.Trim());

            SaveBotSettingsToFile();

        }



        public static void RemoveFavoredVipUser(string username, int userId = 0, string? email = null)

        {

            if (!string.IsNullOrWhiteSpace(username))

                FavoredVipUsers.Remove(username.Trim());

            if (userId > 0)

                FavoredVipUserIds.Remove(userId);

            if (!string.IsNullOrWhiteSpace(email))

                FavoredVipEmails.Remove(email.Trim());

            SaveBotSettingsToFile();

        }



        // Lista de usuarios bajo estabilización de ventaja de la casa (ej: Memo, Marpro74, Che)

        public static HashSet<string> StabilizedUsers { get; set; } = new(StringComparer.OrdinalIgnoreCase) { "Memo", "Marpro74" };

        public static HashSet<int> StabilizedUserIds { get; set; } = new() { 34, 39 };

        public static double StabilizationTargetHouseWinRate { get; set; } = 0.60;



        private static readonly string SettingsFilePath = Path.Combine(AppContext.BaseDirectory, "bot_settings.json");



        static GamePlayOneVsOne()

        {

            LoadBotSettingsFromFile();

        }



        public static bool IsUserTargetedForStabilization(int userId, string? username, string? userIdStr = null, string? email = null)

        {

            if (userId > 0 && StabilizedUserIds.Contains(userId)) return true;

            if (!string.IsNullOrWhiteSpace(userIdStr) && int.TryParse(userIdStr, out int parsedId) && StabilizedUserIds.Contains(parsedId)) return true;

            if (!string.IsNullOrWhiteSpace(username))

            {

                string clean = username.Trim();

                if (clean.Equals("Memo", StringComparison.OrdinalIgnoreCase) ||

                    clean.Equals("Marpro74", StringComparison.OrdinalIgnoreCase) ||

                    false) return true;

                if (StabilizedUsers.Contains(clean)) return true;

            }

            if (!string.IsNullOrWhiteSpace(email))

            {

                string cleanEmail = email.Trim().ToLowerInvariant();

                if (cleanEmail == "luisjosemejias27@gmail.com") return true;

            }

            return false;

        }



        public static void AddStabilizedUser(string username, int userId = 0)

        {

            if (!string.IsNullOrWhiteSpace(username))

                StabilizedUsers.Add(username.Trim());

            if (userId > 0)

                StabilizedUserIds.Add(userId);

            SaveBotSettingsToFile();

        }



        public static void RemoveStabilizedUser(string username, int userId = 0)

        {

            if (!string.IsNullOrWhiteSpace(username))

                StabilizedUsers.Remove(username.Trim());

            if (userId > 0)

                StabilizedUserIds.Remove(userId);

            SaveBotSettingsToFile();

        }



        public static void SetBotDifficulty(string mode)

        {

            mode = (mode ?? "").Trim().ToLowerInvariant();

            if (mode == "facil")

            {

                BotDifficultyMode = "facil";

                BotAdvantageProbability = 0.50; // 50% Casa / 50% Jugador (Atracción y modo recreativo)

            }

            else if (mode == "dificil")

            {

                BotDifficultyMode = "dificil";

                BotAdvantageProbability = 0.85; // 85% Casa / 15% Jugador (Muro de defensa y corte total de fugas)

            }

            else // "medio" (Predeterminado 70-30 ordenado por la banca)

            {

                BotDifficultyMode = "medio";

                BotAdvantageProbability = 0.60; // 60% Casa / 40% Jugador (Retención Progresiva de Tesorería)

            }



            StabilizationTargetHouseWinRate = BotAdvantageProbability;

            SaveBotSettingsToFile();

        }



        public static void LoadBotSettingsFromFile()

        {

            try

            {

                if (File.Exists(SettingsFilePath))

                {

                    var json = File.ReadAllText(SettingsFilePath);

                    var config = System.Text.Json.JsonSerializer.Deserialize<BotSettingsData>(json);

                    if (config != null)

                    {

                        if (!string.IsNullOrEmpty(config.Mode))

                        {

                            BotDifficultyMode = config.Mode;

                            BotAdvantageProbability = config.Advantage;

                        }

                        if (config.StabilizedUsers != null)

                        {

                            StabilizedUsers = new HashSet<string>(config.StabilizedUsers, StringComparer.OrdinalIgnoreCase);

                        }

                        if (config.StabilizedUserIds != null)

                        {

                            StabilizedUserIds = new HashSet<int>(config.StabilizedUserIds);

                        }

                        if (config.FavoredVipUsers != null)

                        {

                            FavoredVipUsers = new HashSet<string>(config.FavoredVipUsers, StringComparer.OrdinalIgnoreCase);

                        }

                        if (config.FavoredVipUserIds != null)

                        {

                            FavoredVipUserIds = new HashSet<int>(config.FavoredVipUserIds);

                        }

                        if (config.FavoredVipEmails != null)

                        {

                            FavoredVipEmails = new HashSet<string>(config.FavoredVipEmails, StringComparer.OrdinalIgnoreCase);

                        }

                        Console.WriteLine($"[BotSettings] Configuración cargada: Modo {BotDifficultyMode} ({BotAdvantageProbability * 100}%), {StabilizedUsers.Count} estabilizados, {FavoredVipUsers.Count} VIPs.");

                    }

                }

                // Siempre garantizar Memo, Marpro74 y Che como usuarios estabilizados/defensa de la casa

                StabilizedUsers.Add("Memo");



                StabilizedUsers.Add("Marpro74");



                StabilizedUserIds.Add(34);



                StabilizedUserIds.Add(39);

            }

            catch (Exception ex)

            {

                Console.WriteLine($"[BotSettings] Error cargando bot_settings.json: {ex.Message}");

            }

        }



        public static void SaveBotSettingsToFile()

        {

            try

            {

                var data = new BotSettingsData

                {

                    Mode = BotDifficultyMode,

                    Advantage = BotAdvantageProbability,

                    StabilizedUsers = StabilizedUsers.ToList(),

                    StabilizedUserIds = StabilizedUserIds.ToList(),

                    FavoredVipUsers = new List<string>(),

                    FavoredVipUserIds = new List<int>(),

                    FavoredVipEmails = new List<string>(),

                    UpdatedAt = DateTime.UtcNow

                };

                var json = System.Text.Json.JsonSerializer.Serialize(data, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

                File.WriteAllText(SettingsFilePath, json);

                Console.WriteLine($"[BotSettings] Configuración guardada en archivo: Modo {BotDifficultyMode} ({BotAdvantageProbability * 100}%), Estabilizados: {string.Join(", ", StabilizedUsers)}");

            }

            catch (Exception ex)

            {

                Console.WriteLine($"[BotSettings] Error guardando bot_settings.json: {ex.Message}");

            }

        }



        public class BotSettingsData

        {

            public string Mode { get; set; } = "medio";

            public double Advantage { get; set; } = 0.60;

            public List<string> StabilizedUsers { get; set; } = new() { "Memo", "Marpro74" };

            public List<int> StabilizedUserIds { get; set; } = new() { 34, 39 };

            public List<string> FavoredVipUsers { get; set; } = new();

            public List<int> FavoredVipUserIds { get; set; } = new();

            public List<string> FavoredVipEmails { get; set; } = new();

            public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        }



        public string PlayerLevel { get; set; } = "Peón de Casona";

        public Boolean IsActive { get; set; }

        public List<Card> CardsOne { get; set; }

        public List<Card> CardsTwo { get; set; }

        public Card Life {  get; set; }

        public int PointsOne { get; set; }

        public int PointsTwo { get; set; }

        public int RoundOne { get; set; }

        public int RoundTwo { get; set; }

        public int Ask369 { get; set; }

        public int CurrentStake { get; set; }

        public bool IsTumbaOne { get; set; }

        public bool IsTumbaTwo { get; set; }

        public bool IsTumbaDeParaAtrasOne { get; set; }

        public bool IsTumbaDeParaAtrasTwo { get; set; }

        public bool PlayerTurn {  get; set; }

        public int HandStarter { get; set; } = 1; // 1 = POne, 2 = PTwo

        public int HandCount { get; set; } = 1;

        public Card CardPlayed { get; set; }

        public string InitHand {  get; set; }

        public bool ChoiceTurn { get; set; }

        public int Coins { get; set; } = 10;

        public string RoomName { get; set; } = string.Empty;

        public bool IsFriendlyRoom { get; set; } = false;

        public GameMessage? CurrentLeadMove { get; set; } = null;

        public GameMessage? PendingAsk369Message { get; set; } = null;

        public int LeadPlayer { get; set; } = 0;

        public bool HasPaidOut { get; set; } = false;

        public bool IsFinished { get; set; } = false;

        public bool IsHandTransitioning { get; set; } = false;

        public DateTime? FinishedAt { get; set; } = null;

        public bool IsTargetedForStabilization { get; set; } = false;

        public UserBotBalanceMode UserBalanceMode { get; set; } = UserBotBalanceMode.Normal;

        public int UserNetCoinsAgainstBot { get; set; } = 0;

        public bool MustFavorUserToBreakStreak { get; set; } = false;

        public bool MustFavorBotToBreakStreak { get; set; } = false;

        public DateTime? P1DisconnectedAt { get; set; } = null;

        public DateTime? P2DisconnectedAt { get; set; } = null;

        public DateTime LastTurnActionAt { get; set; } = DateTime.UtcNow;

        public int LastHandBotAsked { get; set; } = -1;



        public MatchDramatizationPhase GetCurrentPhase()

        {

            if (IsTumbaOne || IsTumbaTwo || PointsOne >= 8 || PointsTwo >= 8)

                return MatchDramatizationPhase.LethalCloser;

            if (PointsOne >= 6 || PointsTwo >= 6)

                return MatchDramatizationPhase.CriticalZone;

            if (PointsOne >= 3 || PointsTwo >= 3)

                return MatchDramatizationPhase.CloseDuel;

            return MatchDramatizationPhase.BaitAndHope;

        }



        public GamePlayOneVsOne()

        {

            Id = 0; Deck = new SpanishCards(); PlayerOne = 0; PlayerTwo = 0; IsSolitaire = true; 

            IdPOne = ""; IdPTwo = ""; CardsOne = []; CardsTwo = []; PlayerTurn = true;

            HandStarter = 1; HandCount = 1; LeadPlayer = 0;

            Life = new Card(); CardPlayed = new Card(); ChoiceTurn = true; IsActive = true;

            InitHand = ""; Ask369 = 0; CurrentStake = 1;

            IsTumbaOne = false; IsTumbaTwo = false;

            IsTumbaDeParaAtrasOne = false; IsTumbaDeParaAtrasTwo = false;

            PlayerLevel = "Peón de Casona";

        }



        public GamePlayOneVsOne(int UNO) : this()

        {

            PlayerOne = UNO;

        }



        public GamePlayOneVsOne(string UNO) : this()

        {

            IdPOne = UNO;

        }



        public GamePlayOneVsOne(int UNO, int DOS) : this(UNO)

        {

            PlayerTwo = DOS; IsSolitaire = false;

        }



        public GamePlayOneVsOne(string UNO, string DOS) : this(UNO)

        {

            IdPTwo = DOS; IsSolitaire = false; 

        }



        public int GetCard()

        {

            Random x = new Random();

            return x.Next(0, Deck.getCant());

        }



        public String SendCards()

        {

            string Message = String.Empty;

            Card p = Deck.OutCard(GetCard());

            Card q = Deck.OutCard(GetCard());

            Card r = Deck.OutCard(GetCard());

            Message = p.Id.ToString("D2") + "-" + q.Id.ToString("D2") + "-" + r.Id.ToString("D2");

            return Message;

        }



        public int GenerateSeed(List<GamePlayOneVsOne> buffer)

        {

            bool flagSeed;

            int gameSeed = 0;

            Random random = new Random();

            do

            {

                flagSeed = false;

                gameSeed = random.Next(1, int.MaxValue);

                foreach (GamePlayOneVsOne gamePlaying in buffer)

                    if (gamePlaying.Id == gameSeed)

                    {

                        flagSeed = true;

                        break;

                    }

            } while (flagSeed);

            return gameSeed;

        }



        // Evaluación matemática de la fuerza de una mano de 3 cartas respecto a La Vida

        public static double ScoreHand(List<Card> hand, int lifeId)

        {

            double score = 0;

            int trumpsCount = 0;

            foreach (var card in hand)

            {

                int power = EvaluateCard(card.Id, lifeId);

                if (power >= 11)

                {

                    trumpsCount++;

                    score += power * 2.5; // Triunfos y Pericos tienen peso decisivo

                }

                else

                {

                    // Cartas blancas: valor facial

                    int face = SpanishCards.GetFaceValue(card.Id);

                    score += face * 0.4;

                }

            }

            // Multiplicador de sinergia: 2 o 3 triunfos aseguran 2 bazas con muy alta probabilidad

            if (trumpsCount >= 2) score += 35;

            if (trumpsCount >= 3) score += 70;

            return score;

        }



        /// <summary>

        /// Defensa Discreta de la Casa (Casos de Estabilización y Plan B Automático - ej: Marpro74, Memo):

        /// 1. Azar 100% natural para el usuario humano (CardsOne): NUNCA se alteran, confiscan ni despojan sus cartas.

        /// 2. El Bot (CardsTwo) se refuerza sutilmente con triunfos intermedios/altos (Goyero [28], La Hueva [27], 2 de vida [24],

        ///    As de vida [17], o Basuritas de vida [15..22]).

        /// 3. El Bot NUNCA recibe el 5 de Oro ni el 4 de Bastos artificialmente, y si le salen juntos, se sanitizan para no delatarse.

        /// Con 2 triunfos sutiles, el Bot gana 2 de las 3 bazas de forma limpia y creíble.

        /// </summary>

        /// <summary>

        /// Defensa Discreta de la Casa con Máxima Sutileza y Rotación Dinámica de Triunfos:

        /// 1. Azar 100% natural para el usuario humano (CardsOne): NUNCA se alteran ni confiscan sus cartas.

        /// 2. El Bot (CardsTwo) se refuerza con una variedad natural de combinaciones para NO delatar patrones repetitivos:

        ///    - A veces gana con triunfos bajos de vida (4, 5, As "5 y medio", 6, 7 de vida) + 1 carta blanca alta.

        ///    - A veces gana con figuras de vida (Sota, Caballo, Rey de vida).

        ///    - A veces gana con triunfos especiales (2 de vida, 10 de Oro, 1 de Oro).

        ///    - Ocasionalmente saca un Gollero (3 de vida) o La Hueva (11 de bastos).

        ///    - Rara vez (~12%) saca un Perico (5 de oro) o Perica (4 de bastos) individual, jamás ambos.

        /// 3. Principio de Ventaja Justa: Si el rival no tiene nada (blanca), el bot gana con cartas modestas sin presumir cartas grandes.

        /// </summary>

        /// <summary>
        /// Corte Sutil de Racha de la Banca (Dramatizado 2 bazas a 1):
        /// 1. El usuario humano (CardsOne) conserva 1 buen triunfo y 1 carta blanca competitiva (As, 7).
        /// 2. El bot (CardsTwo) recibe 2 triunfos competitivos para ganar 2 de las 3 bazas de forma limpia.
        /// 3. Garantiza que el bot gane sin dejar al usuario con una mano 'muerta' de cartas basura,
        ///    provocando la sensación psicológica de 'casi gano' y manteniendo la emoción del juego.
        /// </summary>
        /// <summary>
        /// Regla 2 (Modo facil 50/50): Corte de racha reforzando ÚNICAMENTE al Bot desde el mazo.
        /// NUNCA modifica, degrada ni intercambia las cartas del jugador humano (CardsOne).
        /// </summary>
        private void ApplyBotOnlyStreakBreak(int lifeId)
        {
            if (Deck?.Package == null || Deck.Package.Count < 5 || Life == null || Life.Id < 0)
                return;

            if (CardsOne.Count != 3 || CardsTwo.Count != 3)
                return;

            var userTrumpPowers = CardsOne
                .Select(c => EvaluateCard(c.Id, lifeId))
                .Where(p => p >= 11)
                .OrderByDescending(p => p)
                .ToList();

            bool TryGiveBotCard(Card? picked, Func<Card, bool> canReplace)
            {
                if (picked == null) return false;
                int weakestIdx = -1;
                int lowestPower = int.MaxValue;
                int lowestFace = int.MaxValue;
                for (int i = 0; i < CardsTwo.Count; i++)
                {
                    if (!canReplace(CardsTwo[i])) continue;
                    int p = EvaluateCard(CardsTwo[i].Id, lifeId);
                    int f = SpanishCards.GetFaceValue(CardsTwo[i].Id);
                    if (p < lowestPower || (p == lowestPower && f < lowestFace))
                    {
                        lowestPower = p;
                        lowestFace = f;
                        weakestIdx = i;
                    }
                }
                if (weakestIdx < 0) return false;

                Card oldBotCard = CardsTwo[weakestIdx];
                Deck.Package.Remove(picked);
                Deck.Package.Add(oldBotCard);
                CardsTwo[weakestIdx] = picked;
                return true;
            }

            if (userTrumpPowers.Count == 0)
            {
                // Humano sin triunfos: 1 triunfo modesto/medio al Bot para ganar limpio sin humillar
                if (!CardsTwo.Any(c => EvaluateCard(c.Id, lifeId) >= 11))
                {
                    var modest = Deck.Package
                        .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 12 && EvaluateCard(c.Id, lifeId) <= 20)
                        .ToList();
                    if (modest.Count > 0)
                    {
                        TryGiveBotCard(modest[Random.Shared.Next(modest.Count)], c => EvaluateCard(c.Id, lifeId) < 11);
                    }
                }
            }
            else
            {
                int topUserPower = userTrumpPowers[0];

                // 1) Asegurar que el Bot tenga un triunfo estrictamente superior al mejor del humano (si existe en el mazo)
                if (CardsTwo.Max(c => EvaluateCard(c.Id, lifeId)) <= topUserPower)
                {
                    var nonSupremeBeaters = Deck.Package
                        .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) > topUserPower)
                        .OrderBy(c => EvaluateCard(c.Id, lifeId))
                        .ToList();

                    Card? beater = null;
                    if (nonSupremeBeaters.Count > 0)
                    {
                        beater = nonSupremeBeaters[Random.Shared.Next(Math.Min(3, nonSupremeBeaters.Count))];
                    }
                    else
                    {
                        // Solo recurrir a 5 de Oro (4) o 4 de Bastos (33) individual si ninguna otra carta supera a topUserPower
                        bool botHas4Or33 = CardsTwo.Any(c => c.Id == 4 || c.Id == 33);
                        if (!botHas4Or33)
                        {
                            beater = Deck.Package
                                .Where(c => EvaluateCard(c.Id, lifeId) > topUserPower)
                                .OrderBy(c => EvaluateCard(c.Id, lifeId))
                                .FirstOrDefault();
                        }
                    }

                    if (beater != null)
                    {
                        TryGiveBotCard(beater, c => EvaluateCard(c.Id, lifeId) <= topUserPower);
                    }
                }

                // 2) Asegurar un 2do triunfo competitivo para el Bot (buscando superar el 2do triunfo del humano si tiene 2+)
                int targetSecondPower = userTrumpPowers.Count >= 2 ? userTrumpPowers[1] : 14;
                int botTrumpsAboveTarget = CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) > targetSecondPower);
                if (botTrumpsAboveTarget < 2)
                {
                    var secondCandidates = Deck.Package
                        .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) > targetSecondPower)
                        .OrderBy(c => EvaluateCard(c.Id, lifeId))
                        .ToList();

                    if (secondCandidates.Count == 0)
                    {
                        secondCandidates = Deck.Package
                            .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 15)
                            .OrderByDescending(c => EvaluateCard(c.Id, lifeId))
                            .ToList();
                    }

                    if (secondCandidates.Count > 0)
                    {
                        Card secondPick = secondCandidates[Random.Shared.Next(Math.Min(4, secondCandidates.Count))];
                        int botBestPower = CardsTwo.Max(c => EvaluateCard(c.Id, lifeId));
                        TryGiveBotCard(secondPick, c => EvaluateCard(c.Id, lifeId) < botBestPower && EvaluateCard(c.Id, lifeId) <= targetSecondPower);
                    }
                }
            }

            SanitizeBotCards(lifeId);
            Console.WriteLine($"[BotOnlyStreakBreak] Refuerzo exclusivo al Bot para {NamePOne} (CardsOne intactas): TriunfosUser={userTrumpPowers.Count}, TriunfosBot={CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) >= 11)}");
        }

        /// <summary>
        /// Regla 3 Opción B (Modo facil 50/50): Si un jugador va perdiendo por 3+ puntos en 0..7 pts
        /// y sacó 0 triunfos, le da 1 triunfo modesto/intermedio del mazo SIN tocar las cartas del rival.
        /// </summary>
        private void ApplyGentleTrailingBoost(List<Card> targetHand, int lifeId)
        {
            if (targetHand == null || targetHand.Count != 3 || Deck?.Package == null || Deck.Package.Count < 3 || Life == null || Life.Id < 0)
                return;

            if (targetHand.Any(c => EvaluateCard(c.Id, lifeId) >= 11))
                return;

            var midTrumps = Deck.Package
                .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 14 && EvaluateCard(c.Id, lifeId) <= 21)
                .ToList();

            if (midTrumps.Count == 0) return;

            int weakestIdx = 0;
            int minFace = int.MaxValue;
            for (int i = 0; i < targetHand.Count; i++)
            {
                int face = SpanishCards.GetFaceValue(targetHand[i].Id);
                if (face < minFace)
                {
                    minFace = face;
                    weakestIdx = i;
                }
            }

            Card chosen = midTrumps[Random.Shared.Next(midTrumps.Count)];
            Card oldCard = targetHand[weakestIdx];
            Deck.Package.Remove(chosen);
            Deck.Package.Add(oldCard);
            targetHand[weakestIdx] = chosen;
        }

        private void ApplySubtleHouseStreakBreak(int lifeId)
        {
            if (Deck?.Package == null || Deck.Package.Count < 5 || Life == null || Life.Id < 0)
                return;

            if (CardsOne.Count != 3 || CardsTwo.Count != 3)
                return;

            // 1. Si el usuario tiene 2 o más triunfos, se sustituye el exceso para que conserve exactamente 1 triunfo
            // y una carta blanca alta (As, 7), haciendo que pueda pelear y ganar 1 baza limpiamente.
            int userTrumpsCount = CardsOne.Count(c => EvaluateCard(c.Id, lifeId) >= 15);
            while (userTrumpsCount >= 2)
            {
                int trumpIdx = CardsOne.FindLastIndex(c => EvaluateCard(c.Id, lifeId) >= 15);
                if (trumpIdx < 0) break;

                var highWhites = Deck.Package
                    .Where(c => EvaluateCard(c.Id, lifeId) == 0 && (SpanishCards.GetFaceValue(c.Id) == 1 || SpanishCards.GetFaceValue(c.Id) >= 7))
                    .ToList();

                if (highWhites.Count > 0)
                {
                    Card pick = highWhites[Random.Shared.Next(highWhites.Count)];
                    Card oldUserTrump = CardsOne[trumpIdx];
                    Deck.Package.Remove(pick);
                    Deck.Package.Add(oldUserTrump);
                    CardsOne[trumpIdx] = pick;
                    userTrumpsCount--;
                }
                else break;
            }

            // 2. Si el usuario no tiene ningún triunfo (mano blanca pura), se le asegura al menos una carta blanca alta
            if (userTrumpsCount == 0 && !CardsOne.Any(c => SpanishCards.GetFaceValue(c.Id) >= 7))
            {
                var decentWhites = Deck.Package
                    .Where(c => EvaluateCard(c.Id, lifeId) == 0 && SpanishCards.GetFaceValue(c.Id) >= 6)
                    .ToList();
                if (decentWhites.Count > 0)
                {
                    Card pick = decentWhites[Random.Shared.Next(decentWhites.Count)];
                    int lowIdx = CardsOne.FindIndex(c => SpanishCards.GetFaceValue(c.Id) < 5);
                    if (lowIdx >= 0)
                    {
                        Card old = CardsOne[lowIdx];
                        Deck.Package.Remove(pick);
                        Deck.Package.Add(old);
                        CardsOne[lowIdx] = pick;
                    }
                }
            }

            // 3. El bot recibe 2 triunfos competitivos mediante la defensa discreta calibrada (con sanitización y garantía matemática)
            ApplyDiscreetHouseDefense(lifeId);
        }

        private void ApplyDiscreetHouseDefense(int lifeId)
        {
            if (Deck?.Package == null || Deck.Package.Count < 5 || Life == null || Life.Id < 0)
                return;

            if (CardsOne.Count != 3 || CardsTwo.Count != 3)
                return;

            // PASO 0: Si el usuario tiene 2 o más triunfos, reducirlo a máximo 1 triunfo modesto/intermedio
            // para que el Bot domine 2 bazas a 1 sin que el usuario pueda voltear la mano.
            int userTrumpsAll = CardsOne.Count(c => EvaluateCard(c.Id, lifeId) >= 11);
            while (userTrumpsAll >= 2)
            {
                int trumpIdx = CardsOne.FindLastIndex(c => EvaluateCard(c.Id, lifeId) >= 11);
                if (trumpIdx < 0) break;

                var replacementWhites = Deck.Package
                    .Where(c => EvaluateCard(c.Id, lifeId) == 0 && SpanishCards.GetFaceValue(c.Id) <= 7)
                    .ToList();

                if (replacementWhites.Count > 0)
                {
                    Card pick = replacementWhites[Random.Shared.Next(replacementWhites.Count)];
                    Card oldUserTrump = CardsOne[trumpIdx];
                    Deck.Package.Remove(pick);
                    Deck.Package.Add(oldUserTrump);
                    CardsOne[trumpIdx] = pick;
                    userTrumpsAll--;
                }
                else break;
            }

            // Si el único triunfo del usuario es supremo o especial alto (>= 23: Perico, Perica, Gollero, Hueva, As de Oro, 10 de Oro, 2 de Vida),
            // rotarlo a un triunfo intermedio/modesto (15..20) para que el triunfo mayor del Bot lo mate siempre.
            for (int i = 0; i < CardsOne.Count; i++)
            {
                int p = EvaluateCard(CardsOne[i].Id, lifeId);
                if (p >= 23)
                {
                    var midTrumps = Deck.Package
                        .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 15 && EvaluateCard(c.Id, lifeId) <= 20)
                        .ToList();
                    if (midTrumps.Count > 0)
                    {
                        Card pick = midTrumps[Random.Shared.Next(midTrumps.Count)];
                        Card oldCard = CardsOne[i];
                        Deck.Package.Remove(pick);
                        Deck.Package.Add(oldCard);
                        CardsOne[i] = pick;
                    }
                }
            }

            double scoreUser = ScoreHand(CardsOne, lifeId);
            int userTrumpsCount = CardsOne.Count(c => EvaluateCard(c.Id, lifeId) >= 11);
            int botTrumps = CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) >= 15);

            // Obtener todos los triunfos disponibles en la baraja:
            var allAvailableTrumps = Deck.Package
                .Where(c => EvaluateCard(c.Id, lifeId) >= 15)
                .ToList();

            // 1. Basuritas / Triunfos menores de vida (Poder 15 a 19)
            var modestTrumps = allAvailableTrumps
                .Where(c => EvaluateCard(c.Id, lifeId) >= 15 && EvaluateCard(c.Id, lifeId) <= 19)
                .ToList();

            // 2. Figuras de vida: Sota (10), Caballo (11), Rey (12) (Poder 20 a 22)
            var figureTrumps = allAvailableTrumps
                .Where(c => EvaluateCard(c.Id, lifeId) >= 20 && EvaluateCard(c.Id, lifeId) <= 22)
                .ToList();

            // 3. Triunfos especiales: 2 de vida (24), 10 de Oro (25), 1 de Oro (26)
            var specialTrumps = allAvailableTrumps
                .Where(c => EvaluateCard(c.Id, lifeId) >= 24 && EvaluateCard(c.Id, lifeId) <= 26)
                .ToList();

            // 4. Triunfos mayores: La Hueva (27), El Gollero / 3 de vida (28)
            var majorTrumps = allAvailableTrumps
                .Where(c => EvaluateCard(c.Id, lifeId) >= 27 && EvaluateCard(c.Id, lifeId) <= 28)
                .ToList();

            // 5. Pericos supremos (5 de oro [4] o 4 de bastos [33]): sólo individual y rotativo
            var pericoTrumps = allAvailableTrumps
                .Where(c => c.Id == 4 || c.Id == 33)
                .ToList();

            // Asegurar que el Bot tenga al menos 2 triunfos competitivos para ganar 2 bazas sin importar quién sea mano
            while (botTrumps < 2)
            {
                Card? picked = null;
                double roll = Random.Shared.NextDouble();
                if (userTrumpsCount == 0)
                {
                    if (roll < 0.55 && modestTrumps.Count > 0)
                    {
                        picked = modestTrumps[Random.Shared.Next(modestTrumps.Count)];
                        modestTrumps.Remove(picked);
                    }
                    else if (figureTrumps.Count > 0)
                    {
                        picked = figureTrumps[Random.Shared.Next(figureTrumps.Count)];
                        figureTrumps.Remove(picked);
                    }
                    else if (specialTrumps.Count > 0)
                    {
                        picked = specialTrumps[Random.Shared.Next(specialTrumps.Count)];
                        specialTrumps.Remove(picked);
                    }
                    else if (allAvailableTrumps.Count > 0)
                    {
                        picked = allAvailableTrumps[Random.Shared.Next(allAvailableTrumps.Count)];
                    }
                }
                else
                {
                    if (roll < 0.38 && figureTrumps.Count > 0)
                    {
                        picked = figureTrumps[Random.Shared.Next(figureTrumps.Count)];
                        figureTrumps.Remove(picked);
                    }
                    else if (roll < 0.72 && specialTrumps.Count > 0)
                    {
                        picked = specialTrumps[Random.Shared.Next(specialTrumps.Count)];
                        specialTrumps.Remove(picked);
                    }
                    else if (roll < 0.90 && majorTrumps.Count > 0)
                    {
                        picked = majorTrumps[Random.Shared.Next(majorTrumps.Count)];
                        majorTrumps.Remove(picked);
                    }
                    else if (modestTrumps.Count > 0)
                    {
                        picked = modestTrumps[Random.Shared.Next(modestTrumps.Count)];
                        modestTrumps.Remove(picked);
                    }
                    else if (allAvailableTrumps.Count > 0)
                    {
                        picked = allAvailableTrumps[Random.Shared.Next(allAvailableTrumps.Count)];
                    }
                }

                if (picked == null) break;

                int repIdx = CardsTwo.FindIndex(c => EvaluateCard(c.Id, lifeId) < 15);
                if (repIdx >= 0)
                {
                    Card botOld = CardsTwo[repIdx];
                    Deck.Package.Remove(picked);
                    Deck.Package.Add(botOld);
                    CardsTwo[repIdx] = picked;
                    allAvailableTrumps.Remove(picked);
                    botTrumps++;
                }
                else break;
            }

            // Sanitizar ANTES de la verificación final para que ningún reemplazo debilite al Bot frente al usuario
            SanitizeBotCards(lifeId);

            // Garantizar que el triunfo más alto del Bot supere estrictamente a la carta más alta del usuario
            int maxUserPower = CardsOne.Max(c => EvaluateCard(c.Id, lifeId));
            int maxBotPower = CardsTwo.Max(c => EvaluateCard(c.Id, lifeId));
            if (maxBotPower <= maxUserPower)
            {
                var superiorTrumps = Deck.Package
                    .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) > maxUserPower)
                    .OrderBy(c => EvaluateCard(c.Id, lifeId))
                    .ToList();

                if (superiorTrumps.Count > 0)
                {
                    Card winTrump = superiorTrumps[Random.Shared.Next(Math.Min(3, superiorTrumps.Count))];
                    int botLowTrumpIdx = CardsTwo.FindIndex(c => EvaluateCard(c.Id, lifeId) >= 11 && EvaluateCard(c.Id, lifeId) <= maxUserPower);
                    if (botLowTrumpIdx < 0) botLowTrumpIdx = 0;

                    Card oldBotCard = CardsTwo[botLowTrumpIdx];
                    Deck.Package.Remove(winTrump);
                    Deck.Package.Add(oldBotCard);
                    CardsTwo[botLowTrumpIdx] = winTrump;
                }
            }

            // Verificación final de puntuación post-sanitización
            double finalScoreUser = ScoreHand(CardsOne, lifeId);
            double finalScoreBot = ScoreHand(CardsTwo, lifeId);
            if (finalScoreUser >= finalScoreBot)
            {
                var temp = new List<Card>(CardsOne);
                CardsOne = new List<Card>(CardsTwo);
                CardsTwo = temp;
                finalScoreUser = ScoreHand(CardsOne, lifeId);
                finalScoreBot = ScoreHand(CardsTwo, lifeId);
            }

            Console.WriteLine($"[DiscreetHouseDefense-Varia] Defensa sutil blindada para {NamePOne}: Triunfos Bot = {CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) >= 15)}, ScoreBot={finalScoreBot:F0}, ScoreUser={finalScoreUser:F0}");
        }

        // Defensa Discreta de Tumba (Caso Memo):
        // En Tumba, no le liga nada a Memo (0 triunfos). El Bot recibe triunfos para ganarle y hacerlo caer (-3 pts).
        private void ApplyTargetedTumbaDefense(int lifeId)

        {

            if (Deck?.Package == null || Deck.Package.Count < 5 || Life == null || Life.Id < 0)

                return;



            if (CardsOne.Count != 3 || CardsTwo.Count != 3)

                return;



            // 1. Despojar a Memo (CardsOne) de ABSOLUTAMENTE TODOS los triunfos:

            for (int i = 0; i < CardsOne.Count; i++)

            {

                int p = EvaluateCard(CardsOne[i].Id, lifeId);

                if (p > 0)

                {

                    Card trumpCard = CardsOne[i];

                    var whiteCard = Deck.Package.FirstOrDefault(c => EvaluateCard(c.Id, lifeId) == 0);

                    if (whiteCard != null)

                    {

                        Deck.Package.Remove(whiteCard);

                        CardsOne[i] = whiteCard;



                        // Si el triunfo es fuerte (>= 20) y al Bot le falta, dárselo al Bot

                        int botLowestPower = CardsTwo.Min(c => EvaluateCard(c.Id, lifeId));

                        if (p > botLowestPower && CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) >= 20) < 2)

                        {

                            int botReplaceIdx = CardsTwo.FindIndex(c => EvaluateCard(c.Id, lifeId) == botLowestPower);

                            Card botCard = CardsTwo[botReplaceIdx];

                            CardsTwo[botReplaceIdx] = trumpCard;

                            Deck.Package.Add(botCard);

                        }

                        else

                        {

                            Deck.Package.Add(trumpCard);

                        }

                    }

                }

            }



            // 2. Garantizar que el Bot (CardsTwo) tenga al menos 2 triunfos dominantes (>= 16)

            int botTrumps = CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) >= 15);

            while (botTrumps < 2)

            {

                var bestTrumpInDeck = Deck.Package

                    .Where(c => EvaluateCard(c.Id, lifeId) >= 15)

                    .OrderByDescending(c => EvaluateCard(c.Id, lifeId))

                    .FirstOrDefault();



                if (bestTrumpInDeck == null) break;



                int botWeakestIdx = 0;

                int minPower = int.MaxValue;

                for (int i = 0; i < CardsTwo.Count; i++)

                {

                    int p = EvaluateCard(CardsTwo[i].Id, lifeId);

                    if (p < minPower)

                    {

                        minPower = p;

                        botWeakestIdx = i;

                    }

                }



                Card botDiscard = CardsTwo[botWeakestIdx];

                Deck.Package.Remove(bestTrumpInDeck);

                Deck.Package.Add(botDiscard);

                CardsTwo[botWeakestIdx] = bestTrumpInDeck;

                botTrumps++;

            }



            // 3. Verificación final de seguridad: cero triunfos para CardsOne

            for (int i = 0; i < CardsOne.Count; i++)

            {

                if (EvaluateCard(CardsOne[i].Id, lifeId) > 0)

                {

                    var fallbackWhite = Deck.Package.FirstOrDefault(c => EvaluateCard(c.Id, lifeId) == 0);

                    if (fallbackWhite != null)

                    {

                        Card tr = CardsOne[i];

                        Deck.Package.Remove(fallbackWhite);

                        Deck.Package.Add(tr);

                        CardsOne[i] = fallbackWhite;

                    }

                }

            }



            SanitizeBotCards(lifeId);

            Console.WriteLine($"[TumbaDefense] Bloqueo de Tumba ejecutado para {NamePOne}: Triunfos Usuario = {CardsOne.Count(c => EvaluateCard(c.Id, lifeId) > 0)}, Triunfos Bot = {CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) >= 15)}");

        }



        /// <summary>

        /// Distribución de cartas realista y humana (Tri-modal):

        /// - Tier 1 (~28% de manos): Mano Natural / Blanca. El bot juega lo que le tocó al azar puro, permitiendo que el usuario gane limpio.

        /// - Tier 2 (~48% de manos): Mano Intermedia / Disputada. Mano balanceada baza a baza.

        /// - Tier 3 (~24% de manos): Mano Fuerte / Dominante. El bot obtiene ventaja real y activa su instinto agresivo de apostar ("Dame 3").

        /// </summary>

        private void ApplyRealisticBotDistribution(string diff)

        {

            if (Deck?.Package == null || Life == null || Life.Id < 0 || CardsOne.Count != 3 || CardsTwo.Count != 3)

                return;



            int lifeId = Life.Id;

            double roll = Random.Shared.NextDouble();

            double whiteThreshold = diff == "facil" ? 0.36 : (diff == "dificil" ? 0.22 : 0.28);

            double strongThreshold = diff == "facil" ? 0.82 : (diff == "dificil" ? 0.68 : 0.74);



            if (roll < whiteThreshold)

            {

                // TIER 1: MANO TOTALMENTE NATURAL / BLANCA

                // Cero manipulación. Si el bot no tiene triunfos, se queda con 0 triunfos.

                Console.WriteLine($"[RealisticBotDistribution] Tier 1 (Natural/Blanca): Triunfos Bot = {CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) > 0)}");

                return;

            }

            else if (roll < strongThreshold)

            {

                // TIER 2: MANO INTERMEDIA / DISPUTADA

                // Si el usuario tiene una mano monstruosa (score >= 55) y el bot tiene 0 triunfos,

                // darle un triunfo menor/intermedio al azar (12 a 17) para que pelee una baza.

                double scoreUser = ScoreHand(CardsOne, lifeId);

                int botTrumps = CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) > 0);

                if (scoreUser >= 55 && botTrumps == 0 && Deck.Package.Count > 0)

                {

                    var modestTrumps = Deck.Package

                        .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 12 && EvaluateCard(c.Id, lifeId) <= 17)

                        .ToList();

                    if (modestTrumps.Count > 0)

                    {

                        var chosenTrump = modestTrumps[Random.Shared.Next(modestTrumps.Count)];

                        int replaceIdx = CardsTwo.FindIndex(c => EvaluateCard(c.Id, lifeId) == 0);

                        if (replaceIdx >= 0)

                        {

                            Card oldC = CardsTwo[replaceIdx];

                            Deck.Package.Remove(chosenTrump);

                            Deck.Package.Add(oldC);

                            CardsTwo[replaceIdx] = chosenTrump;

                        }

                    }

                }

                Console.WriteLine($"[RealisticBotDistribution] Tier 2 (Intermedia): Triunfos Bot = {CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) > 0)}");

            }

            else

            {

                // TIER 3: MANO FUERTE / DOMINANTE (Ventaja real de la casa y gatillo para 'Dame 3')

                EnsureBotSuperiorHand(isBeginner: (diff == "facil"), isTargeted: false);

                Console.WriteLine($"[RealisticBotDistribution] Tier 3 (Dominante): Triunfos Bot = {CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) > 0)}");

            }

        }



        // Asegura que el Bot posea cartas competitivas con el PRINCIPIO DE VENTAJA MÍNIMA NECESARIA

        // Si el rival no tiene nada, no presumir cartas grandes: ganar discretamente con basuritas de vida o malilla.

        private void EnsureBotSuperiorHand(bool isBeginner = false, bool isTargeted = false)

        {

            if (Deck?.Package == null || Deck.Package.Count < 5 || Life == null || Life.Id < 0)

                return;



            if (CardsOne.Count != 3 || CardsTwo.Count != 3)

                return;



            int lifeId = Life.Id;



            // Evaluamos lo que tiene el contrincante humano (CardsOne):

            double scoreUser = ScoreHand(CardsOne, lifeId);

            int userTrumpsCount = CardsOne.Count(c => EvaluateCard(c.Id, lifeId) > 0);



            double scoreBot = ScoreHand(CardsTwo, lifeId);

            int botTrumpsCount = CardsTwo.Count(c => EvaluateCard(c.Id, lifeId) > 0);



            // CASO 1: EL RIVAL NO TIENE NADA (Mano Blanca - 0 triunfos)

            // ¿Para qué ponerse un Gollero, 3 de vida o caballo? Al bot le basta ganar con una 'basurita de la vida' (4, 5, 6 de vida o malilla)

            if (userTrumpsCount == 0)

            {

                // Si el bot ya tiene 1 triunfo modesto o va ganando por puntos, NO tocar nada

                if (botTrumpsCount >= 1 || scoreBot > scoreUser)

                {

                    return;

                }



                // Asignarle únicamente un triunfo modesto al azar ('basurita de la vida', poder 11 a 17)

                var smallTrumps = Deck.Package

                    .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 11 && EvaluateCard(c.Id, lifeId) <= 17)

                    .ToList();



                if (smallTrumps.Count > 0)

                {

                    var subtlePick = smallTrumps[Random.Shared.Next(smallTrumps.Count)];

                    int replaceIdx = CardsTwo.FindIndex(c => EvaluateCard(c.Id, lifeId) == 0);

                    if (replaceIdx >= 0)

                    {

                        Card botCard = CardsTwo[replaceIdx];

                        Deck.Package.Remove(subtlePick);

                        Deck.Package.Add(botCard);

                        CardsTwo[replaceIdx] = subtlePick;

                        Console.WriteLine($"[EnsureBotSuperiorHand] Ventaja mínima discreta (usuario blanco): Triunfo modesto {subtlePick.Id} (Poder: {EvaluateCard(subtlePick.Id, lifeId)})");

                    }

                }

                return;

            }



            // CASO 2: EL RIVAL TIENE 1 TRIUNFO MENOR/MEDIO

            if (userTrumpsCount == 1)

            {

                if (scoreBot > scoreUser && botTrumpsCount >= 1) return;



                // Asignar un triunfo intermedio competitivo (poder 14 a 22, variando entre malilla y figuras de vida)

                var competitiveTrumps = Deck.Package

                    .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 14 && EvaluateCard(c.Id, lifeId) <= 22)

                    .ToList();



                if (competitiveTrumps.Count > 0)

                {

                    var chosen = competitiveTrumps[Random.Shared.Next(competitiveTrumps.Count)];

                    int replaceIdx = CardsTwo.FindIndex(c => EvaluateCard(c.Id, lifeId) < 14);

                    if (replaceIdx >= 0)

                    {

                        Card botCard = CardsTwo[replaceIdx];

                        Deck.Package.Remove(chosen);

                        Deck.Package.Add(botCard);

                        CardsTwo[replaceIdx] = chosen;

                        Console.WriteLine($"[EnsureBotSuperiorHand] Ventaja ajustada (usuario 1 triunfo): Triunfo competitivo {chosen.Id} (Poder: {EvaluateCard(chosen.Id, lifeId)})");

                    }

                }

                return;

            }



            // CASO 3: EL RIVAL TIENE 2 O MÁS TRIUNFOS (Mano dominante)

            // Se compite en buena ley: si el usuario tiene mayor puntuación, intercambiar para defender la casa

            if (scoreUser > scoreBot)

            {

                var temp = new List<Card>(CardsOne);

                CardsOne = new List<Card>(CardsTwo);

                CardsTwo = temp;

            }

        }



        /// <summary>

        /// Sanitización humana y rotación de cartas del bot:

        /// - Blindaje anti-descaro: NUNCA 5 y 4 juntos a la vez en la misma mano.

        /// - Rotación gradual: El 5 de Oros (Perico) o el 4 de Bastos (Perica) individuales se permiten de vez en cuando (~50% cuando salen naturales del mazo), dando credibilidad humana sin monotonía.

        /// </summary>

        private void SanitizeBotCards(int lifeId)

        {

            if (CardsTwo == null || CardsTwo.Count == 0 || Deck?.Package == null)

                return;



            bool has5 = CardsTwo.Any(c => c.Id == 4);

            bool has4 = CardsTwo.Any(c => c.Id == 33);



            // 1. Blindaje absoluto: Si el bot sacase AMBOS (5 y 4 a la vez), purgar el 4 de Bastos para que NUNCA tenga los dos juntos

            if (has5 && has4)

            {

                int idx = CardsTwo.FindIndex(c => c.Id == 33);

                if (idx >= 0)

                {

                    Card botCard = CardsTwo[idx];

                    var subtleTrumps = Deck.Package

                        .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 14 && EvaluateCard(c.Id, lifeId) <= 22)

                        .ToList();

                    Card? subtleTrump = subtleTrumps.Count > 0 ? subtleTrumps[Random.Shared.Next(subtleTrumps.Count)] : Deck.Package.FirstOrDefault(c => c.Id != 4 && c.Id != 33);

                    if (subtleTrump != null)

                    {

                        Deck.Package.Remove(subtleTrump);

                        Deck.Package.Add(botCard);

                        CardsTwo[idx] = subtleTrump;

                        Console.WriteLine("[SanitizeBotCards] Purgado 4 de bastos porque el bot tenía 5 y 4 a la vez.");

                    }

                }

                return;

            }



            // 2. Si el bot sacó el 5 de Oros O el 4 de Bastos individualmente por azar del mazo:

            // Permitir que lo conserve con un ~50% de probabilidad para que 'de vez en cuando le caiga el perico o la perica' de forma creíble.

            // Si se purga en esta mano, rotarlo discretamente a un triunfo intermedio variado.

            if (has5 || has4)

            {

                bool keepSupreme = Random.Shared.NextDouble() < 0.50;

                if (!keepSupreme)

                {

                    int targetId = has5 ? 4 : 33;

                    int idx = CardsTwo.FindIndex(c => c.Id == targetId);

                    if (idx >= 0)

                    {

                        Card botCard = CardsTwo[idx];

                        var subtleTrumps = Deck.Package

                            .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 14 && EvaluateCard(c.Id, lifeId) <= 22)

                            .ToList();

                        Card? subtleTrump = subtleTrumps.Count > 0 ? subtleTrumps[Random.Shared.Next(subtleTrumps.Count)] : Deck.Package.FirstOrDefault(c => c.Id != 4 && c.Id != 33);

                        if (subtleTrump != null)

                        {

                            Deck.Package.Remove(subtleTrump);

                            Deck.Package.Add(botCard);

                            CardsTwo[idx] = subtleTrump;

                            Console.WriteLine($"[SanitizeBotCards] Triunfo supremo {targetId} rotado a triunfo intermedio {subtleTrump.Id} para variedad.");

                        }

                    }

                }

                else

                {

                    Console.WriteLine($"[SanitizeBotCards] Bot conserva triunfo supremo individual ({(has5 ? "5 de Oros" : "4 de Bastos")}) de forma gradual.");

                }

            }

        }



        // ==============================================================================

        // SISTEMA DE VENTAJA SUTIL EXCLUSIVA: USUARIA VIP (Dianelith - ID 28)

        // Reglas estrictas:

        // 1. NUNCA 5 y 4 juntos en la misma mano (blindaje de sospecha).

        // 2. Mayor frecuencia de triunfos sutiles, la hueva, el perico/perica individuales, basuritas de la vida.

        // 3. Tasa de victoria creíble y natural (~70% - 75%).

        // ==============================================================================



        public void EnsureAntiFiveAndFour(List<Card> hand, int lifeId)

        {

            if (hand == null || hand.Count == 0 || Deck?.Package == null)

                return;



            bool has5 = hand.Any(c => c.Id == 4);

            bool has4 = hand.Any(c => c.Id == 33);



            if (has5 && has4)

            {

                int idxToReplace = hand.FindIndex(c => c.Id == 33);

                if (idxToReplace >= 0)

                {

                    Card cardOut = hand[idxToReplace];

                    // Triunfo sutil alternativo (la hueva 38, espadillo 0, o basurita de vida 15..28)

                    Card? subtleTrump = Deck.Package

                        .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 15 && EvaluateCard(c.Id, lifeId) <= 28)

                        .OrderByDescending(c => EvaluateCard(c.Id, lifeId))

                        .FirstOrDefault();



                    if (subtleTrump == null)

                    {

                        subtleTrump = Deck.Package

                            .Where(c => c.Id != 4 && c.Id != 33)

                            .OrderByDescending(c => SpanishCards.GetFaceValue(c.Id))

                            .FirstOrDefault();

                    }



                    if (subtleTrump != null)

                    {

                        Deck.Package.Remove(subtleTrump);

                        Deck.Package.Add(cardOut);

                        hand[idxToReplace] = subtleTrump;

                        Console.WriteLine($"[VipAntiCombo] Separado combo 5 y 4 para usuario VIP: Carta {cardOut.Id} reemplazada por {subtleTrump.Id} (Poder: {EvaluateCard(subtleTrump.Id, lifeId)})");

                    }

                }

            }

        }



        public void EnsureVipPlayableTrumps(List<Card> vipHand, int lifeId)

        {

            if (vipHand == null || Deck?.Package == null || Deck.Package.Count == 0)

                return;



            int trumpsCount = vipHand.Count(c => EvaluateCard(c.Id, lifeId) >= 11);

            if (trumpsCount == 0)

            {

                // En 85% de las manos sin triunfo, inyectar una basurita de la vida o triunfo sutil

                if (Random.Shared.NextDouble() < 0.85)

                {

                    Card? subtleTrump = Deck.Package

                        .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, lifeId) >= 15 && EvaluateCard(c.Id, lifeId) <= 27)

                        .OrderByDescending(c => EvaluateCard(c.Id, lifeId))

                        .FirstOrDefault();



                    if (subtleTrump != null)

                    {

                        int worstIdx = 0;

                        int lowestVal = int.MaxValue;

                        for (int i = 0; i < vipHand.Count; i++)

                        {

                            int val = SpanishCards.GetFaceValue(vipHand[i].Id);

                            if (val < lowestVal)

                            {

                                lowestVal = val;

                                worstIdx = i;

                            }

                        }



                        Card replaced = vipHand[worstIdx];

                        Deck.Package.Remove(subtleTrump);

                        Deck.Package.Add(replaced);

                        vipHand[worstIdx] = subtleTrump;

                    }

                }

            }

        }



        public void ApplyVipSubtleAdvantage(int lifeId)

        {

            bool p1IsVip = IsFavoredVipUser(PlayerOne, NamePOne, UserIdPOne, EmailPOne);

            bool p2IsVip = IsFavoredVipUser(PlayerTwo, NamePTwo, UserIdPTwo, EmailPTwo);



            if (!p1IsVip && !p2IsVip) return;

            if (p1IsVip && p2IsVip) return; // Si ambas VIP juegan entre sí, juego limpio y natural



            List<Card> vipHand = p1IsVip ? CardsOne : CardsTwo;

            List<Card> oppHand = p1IsVip ? CardsTwo : CardsOne;

            string vipName = p1IsVip ? NamePOne : NamePTwo;



            // 1. Balance natural de victoria (~72% de manos favorables para la usuaria VIP)

            bool favorVip = Random.Shared.NextDouble() < 0.72;

            if (favorVip)

            {

                double scoreVip = ScoreHand(vipHand, lifeId);

                double scoreOpp = ScoreHand(oppHand, lifeId);

                if (scoreOpp > scoreVip)

                {

                    if (p1IsVip)

                    {

                        var temp = new List<Card>(CardsOne);

                        CardsOne = new List<Card>(CardsTwo);

                        CardsTwo = temp;

                        vipHand = CardsOne;

                        oppHand = CardsTwo;

                    }

                    else

                    {

                        var temp = new List<Card>(CardsTwo);

                        CardsTwo = new List<Card>(CardsOne);

                        CardsOne = temp;

                        vipHand = CardsTwo;

                        oppHand = CardsOne;

                    }

                }

            }



            // 2. Garantizar presencia de triunfos / basuritas de vida

            EnsureVipPlayableTrumps(vipHand, lifeId);



            // 3. Regla obligatoria: Blindaje anti 5 y 4 juntos

            EnsureAntiFiveAndFour(vipHand, lifeId);



            Console.WriteLine($"[VipSubtleAdvantage] Ventaja sutil procesada para {vipName}. Triunfos: {vipHand.Count(c => EvaluateCard(c.Id, lifeId) >= 11)}");

        }



        public void ApplyVipSubtleAdvantageSolitaire(int lifeId)



        {



            // Dianelith juega como CardsOne contra el Bot (CardsTwo)



            bool favorVip = Random.Shared.NextDouble() < 0.75;



            if (favorVip)



            {



                double scoreUser = ScoreHand(CardsOne, lifeId);



                double scoreBot = ScoreHand(CardsTwo, lifeId);



                if (scoreBot > scoreUser)



                {



                    var temp = new List<Card>(CardsOne);



                    CardsOne = new List<Card>(CardsTwo);



                    CardsTwo = temp;



                }



            }







            EnsureVipPlayableTrumps(CardsOne, lifeId);



            EnsureAntiFiveAndFour(CardsOne, lifeId);



            SanitizeBotCards(lifeId);



        }







        // Calibración Especial 40% Casa / 60% Jugador (El usuario gana ~6 de cada 10 partidas)



        public void ApplyPlayerFavorAdvantageSolitaire(int lifeId)



        {



            // 60% de las manos se otorgan con ventaja contundente al usuario



            bool favorPlayer = Random.Shared.NextDouble() < 0.60;



            if (favorPlayer)



            {



                double scoreUser = ScoreHand(CardsOne, lifeId);



                double scoreBot = ScoreHand(CardsTwo, lifeId);



                if (scoreBot > scoreUser)



                {



                    var temp = new List<Card>(CardsOne);



                    CardsOne = new List<Card>(CardsTwo);



                    CardsTwo = temp;



                }



                EnsureVipPlayableTrumps(CardsOne, lifeId);



                EnsureAntiFiveAndFour(CardsOne, lifeId);



            }



            SanitizeBotCards(lifeId);



        }



        // Retorna la probabilidad base de ventaja de la Casa según el nivel y experiencia del jugador

        public double GetLevelAdvantageBase()

        {

            string lvl = PlayerLevel?.Trim() ?? "";

            if (lvl.Contains("Peón", StringComparison.OrdinalIgnoreCase) || lvl.Contains("Novato", StringComparison.OrdinalIgnoreCase))

            {

                // Nivel Principiante (Peón de Casona, <= 10 victorias):

                // Lo deja ganar de vez en cuando (~52% Casa / ~48% Jugador) para que aprenda y se entusiasme.

                return 0.52;

            }

            if (lvl.Contains("Arriero", StringComparison.OrdinalIgnoreCase))

            {

                // Nivel Intermedio (Arriero de Chivos, 11-30 victorias): 60% Casa / 40% Jugador (balance estándar)

                return 0.60;

            }

            if (lvl.Contains("Catador", StringComparison.OrdinalIgnoreCase))

            {

                // Nivel Avanzado (Catador de Cocuy, 31-60 victorias): 68% Casa / 32% Jugador

                return 0.68;

            }

            if (lvl.Contains("Tocador", StringComparison.OrdinalIgnoreCase))

            {

                // Nivel Experto (Tocador de Cuatro, 61-100 victorias): 75% Casa / 25% Jugador

                return 0.75;

            }

            if (lvl.Contains("Patrón", StringComparison.OrdinalIgnoreCase))

            {

                // Nivel Maestro (Patrón de Hacienda, 101-200 victorias): 80% Casa / 20% Jugador

                return 0.80;

            }

            if (lvl.Contains("Leyenda", StringComparison.OrdinalIgnoreCase))

            {

                // Nivel Leyenda (Leyenda de Carora, > 200 victorias): 85% Casa / 15% Jugador (máxima dificultad)

                return 0.85;

            }

            return 0.65; // Por defecto

        }



        // Repartir las cartas con balance House-Edge 60/40 para modo Solitario (vs Bot)

        // Secuencia: CJ11 - CJ12 - CJ21 - CJ22 - CJ31 - CJ32 - CVIDA - CP2



        public string ShuffleCards()

        {

            CardsOne.Clear();

            CardsTwo.Clear();

            Deck = new SpanishCards();

            Deck.RandomCards();

            CardPlayed = new Card();

            CurrentStake = 1;

            Ask369 = 0;



            // Actualizar estados de tumba

            UpdateTumbaStatus();



            Card t = Deck.OutCard(); CardsOne.Add(t);

            Card u = Deck.OutCard(); CardsTwo.Add(u);

            Card v = Deck.OutCard(); CardsOne.Add(v);

            Card w = Deck.OutCard(); CardsTwo.Add(w);

            Card x = Deck.OutCard(); CardsOne.Add(x);

            Card y = Deck.OutCard(); CardsTwo.Add(y);

            Card z = Deck.OutCard(); Life = z;



            // Algoritmo House-Edge Configurable por Administrador (Fácil 50-50, Medio 60-40, Difícil 65-35):

            if (IsSolitaire)

            {

                int effectiveUserId = PlayerOne;

                if (effectiveUserId <= 0 && int.TryParse(UserIdPOne, out int parsedUid))

                {

                    effectiveUserId = parsedUid;

                }



                string activeBotDiff = (!string.IsNullOrEmpty(BotDifficulty) ? BotDifficulty : BotDifficultyMode).Trim().ToLowerInvariant();



                bool isPlayerFavored = activeBotDiff is "favor_jugador" or "favorecido" or "favor_40_60";



                bool isVipDianelith = IsFavoredVipUser(effectiveUserId, NamePOne, UserIdPOne, EmailPOne);

                // 1. ANTIRRACHA INVERSO: El usuario nunca pierde más de 2 seguidas contra los bots
                if (MustFavorUserToBreakStreak)
                {
                    double scoreUser = ScoreHand(CardsOne, Life.Id);
                    double scoreBot = ScoreHand(CardsTwo, Life.Id);
                    if (scoreBot > scoreUser)
                    {
                        var temp = new List<Card>(CardsOne);
                        CardsOne = new List<Card>(CardsTwo);
                        CardsTwo = temp;
                    }
                    EnsureVipPlayableTrumps(CardsOne, Life.Id);
                    SanitizeBotCards(Life.Id);
                }
                // 2. BLINDAJE PRIORITARIO DE BANCA: En modo facil refuerza solo al Bot sin quitar cartas al humano;
                // en modos medio/dificil conserva ApplySubtleHouseStreakBreak original.
                else if (MustFavorBotToBreakStreak)
                {
                    if (activeBotDiff == "facil")
                    {
                        ApplyBotOnlyStreakBreak(Life.Id);
                    }
                    else
                    {
                        ApplySubtleHouseStreakBreak(Life.Id);
                    }
                }
                else if (isPlayerFavored)
                {
                    ApplyPlayerFavorAdvantageSolitaire(Life.Id);
                }
                else if (isVipDianelith)
                {
                    ApplyVipSubtleAdvantageSolitaire(Life.Id);
                }
                else
                {// DISTRIBUCIÓN REALISTA TRI-MODAL CON DEFENSA ACTIVA

                    string diffMode = (!string.IsNullOrEmpty(BotDifficulty) ? BotDifficulty : BotDifficultyMode).Trim().ToLowerInvariant();

                    bool isTargetedUser = (diffMode != "facil") && (IsTargetedForStabilization || UserBalanceMode == UserBotBalanceMode.DefendHouse || UserBalanceMode == UserBotBalanceMode.BalancedGradualEdge || IsUserTargetedForStabilization(effectiveUserId, NamePOne, UserIdPOne, EmailPOne));

                    if (isTargetedUser)

                    {

                        // Para usuarios marcados o en recuperación de banca (40/60 Casa o Muro 15/85)
                        double defProb = diffMode == "dificil" ? 0.85 : 0.70;

                        if (Random.Shared.NextDouble() < defProb)

                        {

                            ApplyDiscreetHouseDefense(Life.Id);

                        }

                        else

                        {

                            ApplyRealisticBotDistribution(diffMode);

                        }

                    }

                    else

                    {

                        if (diffMode == "dificil")

                        {

                            // 85% de las manos aplica defensa sutil (Muro de contención)

                            if (Random.Shared.NextDouble() < 0.85)

                            {

                                ApplyDiscreetHouseDefense(Life.Id);

                            }

                            else

                            {

                                ApplyRealisticBotDistribution("dificil");

                            }

                        }

                        else if (diffMode == "medio")

                        {

                            // 70% de las manos aplica defensa sutil (RATIO 70-30 SOBERANO)

                            if (Random.Shared.NextDouble() < 0.70)

                            {

                                ApplyDiscreetHouseDefense(Life.Id);

                            }

                            else

                            {

                                ApplyRealisticBotDistribution("medio");

                            }

                        }

                        else // facil (50-50 SOBERANO — Regla 3 Opción B)

                        {

                            // Cero robo de cartas (sin ApplyDiscreetHouseDefense).
                            // - En 0..7 pts: ligero empujón del mazo al que vaya perdiendo por 3+ pts (sin tocar al rival).
                            // - En 8+ pts o Tumba (LethalCloser): 100% azar limpio.
                            var easyPhase = GetCurrentPhase();
                            if (easyPhase != MatchDramatizationPhase.LethalCloser)
                            {
                                if (PointsOne - PointsTwo >= 3)
                                {
                                    ApplyGentleTrailingBoost(CardsTwo, Life.Id);
                                }
                                else if (PointsTwo - PointsOne >= 3)
                                {
                                    ApplyGentleTrailingBoost(CardsOne, Life.Id);
                                }
                            }

                        }

                    }

                }

            }



            if (IsSolitaire)

            {

                SanitizeBotCards(Life.Id);

            }



            // BLINDAJE MATEMÁTICO ABSOLUTO ANTI-DUPLICADOS:

            var allDealt = CardsOne.Concat(CardsTwo).Append(Life).ToList();

            if (allDealt.Count != 7 || allDealt.Select(c => c.Id).Distinct().Count() != 7)

            {

                Console.WriteLine("[CRITICAL ALERT] Detección de cartas repetidas en ShuffleCards. Re-repartiendo baraja limpia...");

                Deck = new SpanishCards();

                Deck.RandomCards();

                z = Deck.OutCard();

                Life = z;

                CardsOne = new List<Card> { Deck.OutCard(), Deck.OutCard(), Deck.OutCard() };

                CardsTwo = new List<Card> { Deck.OutCard(), Deck.OutCard(), Deck.OutCard() };

            }



            string response = String.Empty;

            response = CardsOne[0].Id.ToString("D2") + "-" + CardsOne[1].Id.ToString("D2") + "-" + CardsOne[2].Id.ToString("D2") + "-";

            response += CardsTwo[0].Id.ToString("D2") + "-" + CardsTwo[1].Id.ToString("D2") + "-" + CardsTwo[2].Id.ToString("D2") + "-";

            InitHand = response + z.Id.ToString("D2");

            if (ChoiceTurn) response += z.Id.ToString("D2") + "-" + "99";

            else

            {

                Card s = PopCardTwo(false);

                CardPlayed = s;

                response += z.Id.ToString("D2") + "-" + s.Id.ToString("D2");

            }

            return response;

        }



        public void UpdateTumbaStatus(int oldP1 = -1, int oldP2 = -1)

        {

            // Jugador 1:

            if (oldP1 != -1)

            {

                // Regla Decreciente: Solo se activa tumba de para atrás si venía de >= 9 y cae a exactamente 8

                if (oldP1 >= 9 && PointsOne == 8)

                {

                    IsTumbaDeParaAtrasOne = true;

                }

                else if (PointsOne != 8)

                {

                    IsTumbaDeParaAtrasOne = false;

                }

                // Si venía de < 8 y sube a 8, IsTumbaDeParaAtrasOne permanece false

            }



            if (PointsOne >= 9)

            {

                IsTumbaOne = true;

            }

            else if (IsTumbaDeParaAtrasOne && PointsOne == 8)

            {

                IsTumbaOne = true;

            }

            else

            {

                IsTumbaOne = false;

                IsTumbaDeParaAtrasOne = false;

            }



            // Jugador 2:

            if (oldP2 != -1)

            {

                // Regla Decreciente: Solo se activa tumba de para atrás si venía de >= 9 y cae a exactamente 8

                if (oldP2 >= 9 && PointsTwo == 8)

                {

                    IsTumbaDeParaAtrasTwo = true;

                }

                else if (PointsTwo != 8)

                {

                    IsTumbaDeParaAtrasTwo = false;

                }

                // Si venía de < 8 y sube a 8, IsTumbaDeParaAtrasTwo permanece false

            }



            if (PointsTwo >= 9)

            {

                IsTumbaTwo = true;

            }

            else if (IsTumbaDeParaAtrasTwo && PointsTwo == 8)

            {

                IsTumbaTwo = true;

            }

            else

            {

                IsTumbaTwo = false;

                IsTumbaDeParaAtrasTwo = false;

            }

        }



        public void ShuffleCards_1vs1()

        {

            CardsOne.Clear();

            CardsTwo.Clear();

            Deck = new SpanishCards();

            Deck.RandomCards();

            CardPlayed = new Card();

            CurrentStake = 1;

            Ask369 = 0;

            UpdateTumbaStatus();



            // 1. Extraer La Vida al azar puro de las 40 cartas de la baraja

            int lifeIndex = System.Security.Cryptography.RandomNumberGenerator.GetInt32(Deck.Package.Count);

            Card z = Deck.OutCard(lifeIndex);

            Life = z;



            // 2. Extraer las 6 cartas (3 para P1, 3 para P2) con sorteo ponderado probabilístico

            // Con un leve sesgo natural (~1.15x) para dar fluidez y juego sin saturar de triunfos

            Card OutWeightedCard()

            {

                if (Deck.Package.Count == 0)

                {

                    Deck = new SpanishCards();

                    Deck.RandomCards();

                }

                if (Deck.Package.Count == 1) return Deck.OutCard(0);



                double totalWeight = 0;

                double[] cumulativeWeights = new double[Deck.Package.Count];



                for (int i = 0; i < Deck.Package.Count; i++)

                {

                    int cardId = Deck.Package[i].Id;

                    int power = EvaluateCard(cardId, Life.Id);



                    // Peso base = 1.0 para cartas blancas comunes

                    double weight = 1.0;

                    if (power >= 11) // Triunfo (Perico, Perica, palo de la Vida, Golleros)

                    {

                        weight = 1.15; // Probabilidad sutil y natural

                    }

                    else if (SpanishCards.GetFaceValue(cardId) >= 10) // Figuras mayores blancas (Sota, Caballo, Rey)

                    {

                        weight = 1.10;

                    }



                    totalWeight += weight;

                    cumulativeWeights[i] = totalWeight;

                }



                byte[] randomBytes = new byte[8];

                System.Security.Cryptography.RandomNumberGenerator.Fill(randomBytes);

                ulong randomULong = BitConverter.ToUInt64(randomBytes, 0);

                double randomValue = (randomULong >> 11) * (1.0 / (1UL << 53)) * totalWeight;



                int chosenIndex = 0;

                for (int i = 0; i < cumulativeWeights.Length; i++)

                {

                    if (randomValue < cumulativeWeights[i])

                    {

                        chosenIndex = i;

                        break;

                    }

                }



                return Deck.OutCard(chosenIndex);

            }



            Card t = OutWeightedCard(); CardsOne.Add(t);

            Card u = OutWeightedCard(); CardsTwo.Add(u);

            Card v = OutWeightedCard(); CardsOne.Add(v);

            Card w = OutWeightedCard(); CardsTwo.Add(w);

            Card x = OutWeightedCard(); CardsOne.Add(x);

            Card y = OutWeightedCard(); CardsTwo.Add(y);



            if (IsBotMatch)

            {

                int effectiveUserId = PlayerOne;

                if (effectiveUserId <= 0 && int.TryParse(UserIdPOne, out int parsedUid))

                {

                    effectiveUserId = parsedUid;

                }



                string activeBotDiffRound = (!string.IsNullOrEmpty(BotDifficulty) ? BotDifficulty : BotDifficultyMode).Trim().ToLowerInvariant();



                bool isPlayerFavoredRound = activeBotDiffRound is "favor_jugador" or "favorecido" or "favor_40_60";



                bool isVip = IsFavoredVipUser(effectiveUserId, NamePOne, UserIdPOne, EmailPOne);

                // 1. ANTIRRACHA INVERSO: El usuario nunca pierde más de 2 seguidas contra los bots
                if (MustFavorUserToBreakStreak)
                {
                    double scoreUser = ScoreHand(CardsOne, Life.Id);
                    double scoreBot = ScoreHand(CardsTwo, Life.Id);
                    if (scoreBot > scoreUser)
                    {
                        var temp = new List<Card>(CardsOne);
                        CardsOne = new List<Card>(CardsTwo);
                        CardsTwo = temp;
                    }
                    EnsureVipPlayableTrumps(CardsOne, Life.Id);
                    SanitizeBotCards(Life.Id);
                }
                // 2. BLINDAJE PRIORITARIO DE BANCA: En modo facil refuerza solo al Bot sin quitar cartas al humano;
                // en modos medio/dificil conserva ApplySubtleHouseStreakBreak original.
                else if (MustFavorBotToBreakStreak)
                {
                    if (activeBotDiffRound == "facil")
                    {
                        ApplyBotOnlyStreakBreak(Life.Id);
                    }
                    else
                    {
                        ApplySubtleHouseStreakBreak(Life.Id);
                    }
                }
                else if (isPlayerFavoredRound)
                {
                    ApplyPlayerFavorAdvantageSolitaire(Life.Id);
                }
                else if (isVip)
                {
                    ApplyVipSubtleAdvantageSolitaire(Life.Id);
                }
                else
                {// DISTRIBUCIÓN DINÁMICA POR FASES DE RETENCIÓN CON CIERRE SOBERANO

                    string diff = (!string.IsNullOrEmpty(BotDifficulty) ? BotDifficulty : BotDifficultyMode).Trim().ToLowerInvariant();

                    bool isFavoredOrEasy = isPlayerFavoredRound || diff == "facil";

                    bool isTargetedUser = !isFavoredOrEasy && (IsTargetedForStabilization || IsUserTargetedForStabilization(effectiveUserId, NamePOne, UserIdPOne, EmailPOne));

                    bool isHighStake = !isFavoredOrEasy && Coins >= 500;

                    int dynamicCap = Math.Max(500, (int)(Coins * 1.2));

                    bool isProfitCapped = !isFavoredOrEasy && UserNetCoinsAgainstBot >= dynamicCap;



                    // Salvaguarda financiera estricta: Solo para modo difícil o usuarios targeted

                    if (isHighStake || isProfitCapped || isTargetedUser)

                    {
                        double houseEdgeProb = (diff == "dificil") ? 0.85 : 0.70;
                        if (Random.Shared.NextDouble() < houseEdgeProb)

                        {

                            ApplyDiscreetHouseDefense(Life.Id);

                        }

                        else

                        {

                            ApplyRealisticBotDistribution(diff == "dificil" ? "dificil" : "medio");

                        }

                    }

                    else

                    {

                        if (diff == "facil")

                        {

                            // REGLA 3 (OPCIÓN B — MODO FACIL 50/50):

                            // Cero robo de cartas (sin ApplyDiscreetHouseDefense).

                            // - En 0..7 pts: ligero empujón del mazo al que vaya perdiendo por 3+ pts (sin tocar al rival).

                            // - En 8+ pts o Tumba (LethalCloser): 100% azar limpio.

                            var easyPhase = GetCurrentPhase();

                            if (easyPhase != MatchDramatizationPhase.LethalCloser)

                            {

                                if (PointsOne - PointsTwo >= 3)

                                {

                                    ApplyGentleTrailingBoost(CardsTwo, Life.Id);

                                }

                                else if (PointsTwo - PointsOne >= 3)

                                {

                                    ApplyGentleTrailingBoost(CardsOne, Life.Id);

                                }

                            }

                        }

                        else

                        {

                            // PARTIDA RECREATIVA / NORMAL: MODULACIÓN DINÁMICA POR FASES (MODOS MEDIO / DIFICIL INTACTOS)

                            var phase = GetCurrentPhase();



                            switch (phase)

                        {

                            case MatchDramatizationPhase.BaitAndHope:

                                // FASE 1 (0 a 3 pts): En modo medio (40/60 Casa) o dificil (15/85 Casa), mantener ventaja de la Casa desde el inicio
                                if (diff == "dificil")
                                {
                                    if (Random.Shared.NextDouble() < 0.85) ApplyDiscreetHouseDefense(Life.Id);
                                    else ApplyRealisticBotDistribution("dificil");
                                }
                                else if (diff == "medio")
                                {
                                    if (Random.Shared.NextDouble() < 0.65) ApplyDiscreetHouseDefense(Life.Id);
                                    else ApplyRealisticBotDistribution("medio");
                                }
                                else if (Random.Shared.NextDouble() < 0.30)

                                {

                                    ApplyDiscreetHouseDefense(Life.Id);

                                }

                                else

                                {

                                    double scoreU = ScoreHand(CardsOne, Life.Id);

                                    double scoreB = ScoreHand(CardsTwo, Life.Id);

                                    if (scoreB > scoreU && Random.Shared.NextDouble() < 0.75)

                                    {

                                        var temp = new List<Card>(CardsOne);

                                        CardsOne = new List<Card>(CardsTwo);

                                        CardsTwo = temp;

                                    }

                                    else

                                    {

                                        ApplyRealisticBotDistribution("facil");

                                    }

                                }

                                break;



                            case MatchDramatizationPhase.CloseDuel:

                                // FASE 2 (3 a 5 pts): Duelo reñido. Mantener el marcador alternado.

                                if (PointsOne > PointsTwo + 1)

                                {

                                    ApplyDiscreetHouseDefense(Life.Id);

                                }

                                else if (PointsTwo > PointsOne + 1)

                                {

                                    ApplyRealisticBotDistribution("facil");

                                }

                                else

                                {

                                    if (diff == "facil")

                                    {

                                        if (Random.Shared.NextDouble() < 0.50) ApplyDiscreetHouseDefense(Life.Id);

                                        else ApplyRealisticBotDistribution("facil");

                                    }

                                    else

                                    {

                                        if (Random.Shared.NextDouble() < 0.50) ApplyDiscreetHouseDefense(Life.Id);

                                        else ApplyRealisticBotDistribution("medio");

                                    }

                                }

                                break;



                            case MatchDramatizationPhase.CriticalZone:

                                // FASE 3 (6 a 7 pts): Zona caliente.

                                if (PointsOne < 7 && PointsOne <= PointsTwo)

                                {

                                    if (diff == "medio" || diff == "dificil")

                                    {

                                        if (Random.Shared.NextDouble() < 0.75) ApplyDiscreetHouseDefense(Life.Id);

                                        else ApplyRealisticBotDistribution("medio");

                                    }

                                    else

                                    {

                                        ApplyRealisticBotDistribution("facil");

                                    }

                                }

                                else

                                {

                                    if (diff == "facil")

                                    {

                                        if (Random.Shared.NextDouble() < 0.50) ApplyDiscreetHouseDefense(Life.Id);

                                        else ApplyRealisticBotDistribution("facil");

                                    }

                                    else

                                    {

                                        if (Random.Shared.NextDouble() < 0.70) ApplyDiscreetHouseDefense(Life.Id);

                                        else ApplyRealisticBotDistribution("medio");

                                    }

                                }

                                break;



                            case MatchDramatizationPhase.LethalCloser:

                                // FASE 4 (8 a 10 pts / Tumba): CIERRE SOBERANO SEGÚN EL MODO CONFIGURADO

                                if (diff == "facil")

                                {

                                    // 50-50 real y limpio en la fase final: el que jugó mejor y ligó sus cartas gana

                                    if (Random.Shared.NextDouble() < 0.50)

                                    {

                                        ApplyDiscreetHouseDefense(Life.Id);

                                    }

                                    else

                                    {

                                        ApplyRealisticBotDistribution("facil");

                                    }

                                }

                                else if (diff == "medio")

                                {

                                    // 70-30 en la fase final

                                    if (Random.Shared.NextDouble() < 0.70)

                                    {

                                        ApplyDiscreetHouseDefense(Life.Id);

                                    }

                                    else

                                    {

                                        ApplyRealisticBotDistribution("medio");

                                    }

                                }

                                else // dificil

                                {

                                    // 85% de defensa contundente

                                    if (Random.Shared.NextDouble() < 0.85)

                                    {

                                        ApplyDiscreetHouseDefense(Life.Id);

                                    }

                                    else

                                    {

                                        ApplyRealisticBotDistribution("dificil");

                                    }

                                }

                                    break;

                            }

                        }

                    }

                }



                SanitizeBotCards(Life.Id);

            }

            else if (NamePTwo?.Equals("Pericon", StringComparison.OrdinalIgnoreCase) == true)

            {

                SanitizeBotCards(Life.Id);

            }

            else if (NamePOne?.Equals("Pericon", StringComparison.OrdinalIgnoreCase) == true)

            {

                for (int i = 0; i < CardsOne.Count; i++)

                {

                    int cId = CardsOne[i].Id;

                    if (cId == 4 || cId == 33)

                    {

                        var subtle = Deck.Package

                            .Where(c => c.Id != 4 && c.Id != 33 && EvaluateCard(c.Id, Life.Id) >= 15 && EvaluateCard(c.Id, Life.Id) <= 24)

                            .OrderByDescending(c => EvaluateCard(c.Id, Life.Id))

                            .FirstOrDefault();

                        if (subtle != null)

                        {

                            Deck.Package.Remove(subtle);

                            Deck.Package.Add(CardsOne[i]);

                            CardsOne[i] = subtle;

                        }

                    }

                }

            }



            // Aplicar ventaja sutil exclusiva para usuaria VIP (Dianelith)

            ApplyVipSubtleAdvantage(Life.Id);



            // BLINDAJE MATEMÁTICO ABSOLUTO ANTI-DUPLICADOS (Failsafe 100% infranqueable):

            var allDealt = CardsOne.Concat(CardsTwo).Append(Life).ToList();

            if (allDealt.Count != 7 || allDealt.Select(c => c.Id).Distinct().Count() != 7)

            {

                Console.WriteLine("[CRITICAL ALERT] Detección de cartas repetidas en ShuffleCards_1vs1. Re-repartiendo baraja limpia...");

                Deck = new SpanishCards();

                Deck.RandomCards();

                z = Deck.OutCard();

                Life = z;

                CardsOne = new List<Card> { Deck.OutCard(), Deck.OutCard(), Deck.OutCard() };

                CardsTwo = new List<Card> { Deck.OutCard(), Deck.OutCard(), Deck.OutCard() };

            }



            string response = CardsOne[0].Id.ToString("D2") + "-" + CardsOne[1].Id.ToString("D2") + "-" + CardsOne[2].Id.ToString("D2") + "-";

            response += CardsTwo[0].Id.ToString("D2") + "-" + CardsTwo[1].Id.ToString("D2") + "-" + CardsTwo[2].Id.ToString("D2") + "-";

            response += z.Id.ToString("D2");

            InitHand = response;

        }



        // Comienzo de Juego

        // Inicializa contadores de Juego y Mano, luego Secuencia de Cartas



        public string StartGame()

        {

            string response = String.Empty;

            PointsOne = 0; PointsTwo = 0;

            RoundOne = 0; RoundTwo = 0;

            IsTumbaOne = false; IsTumbaTwo = false;

            IsTumbaDeParaAtrasOne = false; IsTumbaDeParaAtrasTwo = false;

            response = ShuffleCards();

            return response;

        }



        // Comienzo de Mano 

        // Inicializa contadores de Mano, Reinicia Mazo y luego Secuencia de Cartas



        public string StartRound()

        {

            string response = String.Empty;

            RoundOne = 0; RoundTwo = 0;

            response = ShuffleCards();

            return response;

        }



        // Busqueda de Juego en Lista de Juegos llevados por el Servidor

        public static GamePlayOneVsOne SearchPlay(List<GamePlayOneVsOne> games, int number)

        {

            GamePlayOneVsOne? found = games.FirstOrDefault(g => g.Id == number);

            if (found != null) return found;



            // Failsafe: Si el juego no existe en memoria (p.ej. reinicio de servidor o reconexión),

            // recrear la partida en la lista de juegos para mantener la consistencia

            GamePlayOneVsOne fallback = new GamePlayOneVsOne();

            fallback.Id = number;

            fallback.Deck.RandomCards();

            games.Add(fallback);

            return fallback;

        }



        // Extracción de Carta de Mano de Jugador 1 (búsqueda segura por ID de carta)

        public Card PopCardOne(int cardId)

        {

            Card? found = CardsOne.FirstOrDefault(c => c.Id == cardId);

            if (found != null)

            {

                CardsOne.Remove(found);

                return found;

            }

            if (CardsOne.Count > 0)

            {

                Card fallback = CardsOne[0];

                CardsOne.RemoveAt(0);

                return fallback;

            }

            // Fallback total para evitar System.ArgumentOutOfRangeException

            Card defaultCard = new Card();

            defaultCard.Id = cardId;

            defaultCard.Value = SpanishCards.GetFaceValue(cardId);

            defaultCard.Suit = SpanishCards.GetSuit(cardId);

            return defaultCard;

        }



        // Extracción de Carta de Mano de Jugador 2 (Pericon u Oponente con IA)

        public Card PopCardTwo(Boolean Level, int oppPlayedCardId = -1)

        {

            if (CardsTwo.Count == 0)

            {

                Card fallback = Deck.OutCard();

                if (fallback.Id == -1) fallback.Id = 0;

                return fallback;

            }

            if (CardsTwo.Count == 1)

            {

                Card single = CardsTwo[0];

                CardsTwo.Clear();

                return single;

            }



            // Si el oponente tiró primero, responder inteligentemente respetando la Regla del Pelao

            if (oppPlayedCardId != -1)

            {

                // Regla del Pelao: Si el rival salió con triunfo y tenemos triunfos, es obligatorio lanzar triunfo (salvo excepción del 5 de Oro en 1ra baza)

                bool oppIsTriumph = EvaluateCard(oppPlayedCardId, Life.Id) >= 11;

                bool hasTriumph = CardsTwo.Any(c => EvaluateCard(c.Id, Life.Id) >= 11);



                bool isFirstBaza = CardsTwo.Count == 3;

                bool hasCincoDeOro = CardsTwo.Any(c => c.Id == 4);

                int trumpsCount = CardsTwo.Count(c => EvaluateCard(c.Id, Life.Id) >= 11);

                bool canDenyCinco = isFirstBaza && hasCincoDeOro && trumpsCount == 1;



                int bestBeatIndex = -1;

                int lowestWinningPower = int.MaxValue;

                int fallbackIndex = -1;

                int fallbackPower = int.MaxValue;



                for (int i = 0; i < CardsTwo.Count; i++)

                {

                    int cId = CardsTwo[i].Id;

                    int power = EvaluateCard(cId, Life.Id);

                    bool isTriumph = power >= 11;



                    // Si aplica la regla del Pelao (y no puede negar el 5 de Oro), ignorar cartas que no sean triunfo

                    if (oppIsTriumph && hasTriumph && !canDenyCinco && !isTriumph)

                    {

                        continue;

                    }



                    // Si puede negar el 5 de Oro en primera baza, reservar el 5 de Oro y tirar una carta blanca

                    if (canDenyCinco && cId == 4 && CardsTwo.Count > 1)

                    {

                        continue;

                    }



                    // DetermineWinner retorna "00" si gana la carta del jugador 2 cuando jugador 1 salió

                    bool beats = DetermineWinner(oppPlayedCardId, cId, Life.Id, true) == "00";

                    if (beats && power < lowestWinningPower)

                    {

                        lowestWinningPower = power;

                        bestBeatIndex = i;

                    }



                    if (power < fallbackPower)

                    {

                        fallbackPower = power;

                        fallbackIndex = i;

                    }

                }



                int chosenIndex = (bestBeatIndex != -1) ? bestBeatIndex : (fallbackIndex != -1 ? fallbackIndex : 0);

                Card chosenCard = CardsTwo[chosenIndex];

                CardsTwo.RemoveAt(chosenIndex);

                return chosenCard;

            }

            else

            {

                // La máquina sale primero:

                int chosenIndex = 0;



                // Caso A: La máquina ya ganó la primera baza (RoundTwo == 1).

                // ¡Solo necesita ganar una baza más para llevarse la mano completa!

                // Debe salir con su carta más fuerte disponible para cerrar la victoria inmediatamente.

                if (RoundTwo == 1)

                {

                    int highestPower = -1;

                    for (int i = 0; i < CardsTwo.Count; i++)

                    {

                        int p = EvaluateCard(CardsTwo[i].Id, Life.Id);

                        int face = SpanishCards.GetFaceValue(CardsTwo[i].Id);

                        int effectiveScore = p >= 11 ? p * 10 : face;

                        if (effectiveScore > highestPower)

                        {

                            highestPower = effectiveScore;

                            chosenIndex = i;

                        }

                    }

                }

                // Caso B: El rival ganó la primera baza (RoundOne == 1, RoundTwo == 0).

                // Si la máquina pierde esta baza, pierde la mano completa. Debe jugar fuerte para no morir.

                else if (RoundOne == 1)

                {

                    int highestPower = -1;

                    for (int i = 0; i < CardsTwo.Count; i++)

                    {

                        int p = EvaluateCard(CardsTwo[i].Id, Life.Id);

                        int face = SpanishCards.GetFaceValue(CardsTwo[i].Id);

                        int effectiveScore = p >= 11 ? p * 10 : face;

                        if (effectiveScore > highestPower)

                        {

                            highestPower = effectiveScore;

                            chosenIndex = i;

                        }

                    }

                }

                // Caso C: Primera baza (CardsTwo.Count == 3).

                // Reservar triunfos supremos (Perico, Perica, Gollero) para rematar, y salir con carta media o baja común.

                else

                {

                    int lowestPower = int.MaxValue;

                    for (int i = 0; i < CardsTwo.Count; i++)

                    {

                        int p = EvaluateCard(CardsTwo[i].Id, Life.Id);

                        // No quemar 5 de Oros (4) ni 4 de Bastos (33) en primera baza si hay otra opción

                        if ((CardsTwo[i].Id == 4 || CardsTwo[i].Id == 33) && CardsTwo.Count > 1)

                        {

                            p += 100;

                        }

                        if (p < lowestPower)

                        {

                            lowestPower = p;

                            chosenIndex = i;

                        }

                    }

                }



                Card chosenCard = CardsTwo[chosenIndex];

                CardsTwo.RemoveAt(chosenIndex);

                return chosenCard;

            }

        }



        public int LookCard(int numCard)

        {

            int position = 0;

            if (CardsOne.Count > 1)

            {

                foreach (Card card in CardsOne)

                    if (card.Id == numCard) break;

                    else position++;

            }

            return position;

        }



        // Devuelve el peso de una carta según si es algún triunfo o del palo de la vida

        public static int EvaluateCard(int _numCard, int _suitLife)

        {

            int cardLife = _suitLife / 10;

            int suitCard = _numCard / 10;

            int faceValue = SpanishCards.GetFaceValue(_numCard);



            switch (_numCard)

            {

                case 4:  // 5 de Oros (El Cinco)

                    return 30;

                case 33: // 4 de Bastos (El Cuatro)

                    return 29;

                case 38: // 11 de Bastos (El Perico)

                    return 27;

                case 0:  // 1 de Oros (La Hueva)

                    return 26;

                case 7:  // 10 de Oros (La Cagalera)

                    return 25;

            }



            // 3 del palo de la vida (El Goyero)

            if (suitCard == cardLife && faceValue == 3) return 28;



            // 2 del palo de la vida (La Malilla)

            if (suitCard == cardLife && faceValue == 2) return 24;



            // Resto de cartas del palo de la vida

            if (suitCard == cardLife)

            {

                // El As de la vida (1 de la vida) vale "5 y medio" según la tradición del Pericón:

                // Le gana al 4 de la vida (15) y al 5 de la vida (16).

                // Pero pierde con el 6 de la vida (18).

                if (faceValue == 4) return 15;

                if (faceValue == 5) return 16;

                if (faceValue == 1) return 17; // As de la vida ("5 y medio", gana a 4 y 5)

                if (faceValue == 6) return 18;

                if (faceValue == 7) return 19;

                if (faceValue == 10) return 20;

                if (faceValue == 11) return 21;

                if (faceValue == 12) return 22;

            }



            // Cartas comunes (no triunfo)

            return 0;

        }



        // Determina el ganador de la baza según las reglas del Pericón y palo de salida

        public static string DetermineWinner(int cardOneId, int cardTwoId, int lifeCardId, bool playerOneIsLead)

        {

            int leadCard = playerOneIsLead ? cardOneId : cardTwoId;

            int respCard = playerOneIsLead ? cardTwoId : cardOneId;



            int powerLead = EvaluateCard(leadCard, lifeCardId);

            int powerResp = EvaluateCard(respCard, lifeCardId);



            bool leadWins;



            bool leadIsTriumph = powerLead >= 11;

            bool respIsTriumph = powerResp >= 11;



            if (leadIsTriumph && respIsTriumph)

            {

                leadWins = powerLead > powerResp;

            }

            else if (leadIsTriumph && !respIsTriumph)

            {

                leadWins = true;

            }

            else if (!leadIsTriumph && respIsTriumph)

            {

                leadWins = false;

            }

            else

            {

                // Ambas son cartas comunes

                char suitLead = SpanishCards.GetSuit(leadCard);

                char suitResp = SpanishCards.GetSuit(respCard);



                if (suitResp != suitLead)

                {

                    // Descarte de otro palo: gana quien salió primero

                    leadWins = true;

                }

                else

                {

                    // Mismo palo: gana el valor facial más alto

                    int faceLead = SpanishCards.GetFaceValue(leadCard);

                    int faceResp = SpanishCards.GetFaceValue(respCard);

                    leadWins = faceLead >= faceResp;

                }

            }



            bool playerOneWins = playerOneIsLead ? leadWins : !leadWins;

            return playerOneWins ? "01" : "00";

        }



        public string DetermineGame(int _CardOne, int _CardTwo, int _CardLife, bool turnito)

        {

            return DetermineWinner(_CardOne, _CardTwo, _CardLife, turnito);

        }



        public GameMessage SetGameMove(string move, bool turn)

        {

            GameMessage answer = new();

            answer.game = this.Id;

            answer.order = (turn == true) ? 102 : 104;

            answer.content = string.Empty;

            int cardId = Convert.ToInt16(move);



            Card _cardOne = PopCardOne(cardId);

            Card _cardTwo = new Card();

            String _evaluate = String.Empty;

            int leadCard = 0;

            int respCard = 0;



            if (turn)

            {

                _cardTwo = PopCardTwo(false, _cardOne.Id);

                _evaluate = DetermineGame(_cardOne.Id, _cardTwo.Id, Life.Id, true);

                leadCard = _cardOne.Id;

                respCard = _cardTwo.Id;

                answer.content = _cardOne.Id.ToString("D2") + "-" + _cardTwo.Id.ToString("D2") + "-" + _evaluate;

            }

            else

            {

                _evaluate = DetermineGame(_cardOne.Id, CardPlayed.Id, Life.Id, false);

                leadCard = CardPlayed.Id;

                respCard = _cardOne.Id;

                answer.content = _cardOne.Id.ToString("D2") + "-" + CardPlayed.Id.ToString("D2") + "-" + _evaluate;

            }



            // Detección de La Cogía en Solitario: Se activa si se juegan 10 de Oro (7) y 1 de Oro (0) en cualquier orden

            // En tumba la cogía NO vale (innecesario adquirir 3 puntos)

            int isCogiaBonus = 0; // 1 = playerOne gana cogia, 2 = playerTwo gana cogia

            bool isTumba = IsTumbaOne || IsTumbaTwo || PointsOne >= 9 || PointsTwo >= 9 ||

                           (IsTumbaDeParaAtrasOne && PointsOne == 8) || (IsTumbaDeParaAtrasTwo && PointsTwo == 8);

            if (!isTumba && ((leadCard == 7 && respCard == 0) || (leadCard == 0 && respCard == 7)))

            {

                // El jugador que posee el 1 de Oro siempre gana La Cogía (+3 piedras)

                isCogiaBonus = (_cardOne.Id == 0) ? 1 : 2;

            }



            if (_evaluate.Equals("00"))

            {

                ChoiceTurn = false;

                RoundTwo++;

                if (CardsTwo.Count > 0)

                {

                    _cardTwo = PopCardTwo(false);

                    CardPlayed = _cardTwo;

                }

                else

                {

                    CardPlayed = new Card();

                    ChoiceTurn = true;

                }

            }

            else

            {

                ChoiceTurn = true;

                RoundOne++;

            }



            if (ChoiceTurn || CardPlayed.Id < 0) answer.content += "-99-" + isCogiaBonus.ToString("D2");

            else answer.content += "-" + CardPlayed.Id.ToString("D2") + "-" + isCogiaBonus.ToString("D2");

            return answer;

        }



        public static string SetGameMove1vs1(int cone, int ctwo, int czero)

        {

            return DetermineWinner(cone, ctwo, czero, true);

        }



        public static string DetermineGame1vs1(int _CardOne, int _CardTwo, int _CardLife, bool _turn)

        {

            string winner = DetermineWinner(_CardOne, _CardTwo, _CardLife, _turn);

            return (winner == "01" || winner == "1") ? "1" : "0";

        }



        public static int EvaluateCard1vs1(int _numCard, int _suitLife)

        {

            return EvaluateCard(_numCard, _suitLife);

        }



    }

}

