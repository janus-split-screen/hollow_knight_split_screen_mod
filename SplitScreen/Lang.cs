using System.Collections.Generic;
using TeamCherry.Localization;

namespace SplitScreen;

/// The mod's few words, in the languages of the game. They are looked up by the English ones, which are also what
/// shows where there is no translation.
public static class Lang {
    private static readonly string[] codes = { "DE", "FR", "ES", "IT", "PT", "RU", "JA", "KO", "ZH", "ZH_TW" };

    private static int Column {
        get {
            var c = Language.CurrentLanguage().ToString();
            if (c == "ZH_TW") return codes.Length - 1; // written differently from ZH, which it starts with
            for (int i = 0; i < codes.Length; i++) if (c.StartsWith(codes[i])) return i;
            return -1;
        }
    }

    /// Writing that the game's title lettering doesn't have.
    public static bool OwnLetters => Column is >= 5;

    public static string T(string english) => Column is var i and >= 0 && table.TryGetValue(english, out var row) ? row[i] : english;
    public static string T(string english, params object[] with) => string.Format(T(english), with);

    private static readonly Dictionary<string, string[]> table = new() {
        { "{0}: {1}", new[] { "{0}: {1}", "{0} : {1}", "{0}: {1}", "{0}: {1}", "{0}: {1}", "{0}: {1}", "{0}：{1}", "{0}: {1}", "{0}：{1}", "{0}：{1}" } },
        { "Split Screen could not load", new[] { "Split Screen konnte nicht geladen werden", "Split Screen n’a pas pu se charger", "No se pudo cargar Split Screen", "Impossibile caricare Split Screen", "Não foi possível carregar o Split Screen", "Split Screen не удалось загрузить", "Split Screenを読み込めませんでした", "Split Screen을 불러오지 못했습니다", "Split Screen 加载失败", "Split Screen 載入失敗" } },
        { "Please update the game: it is version {0}, the mod needs {1}", new[] { "Bitte aktualisiere das Spiel: aktuell {0}, die Mod braucht {1}", "Mettez le jeu à jour : version actuelle {0}, le mod requiert la {1}", "Actualiza el juego: es la versión {0} y el mod necesita la {1}", "Aggiorna il gioco: è la versione {0}, la mod richiede la {1}", "Atualize o jogo: a versão é {0}, o mod precisa da {1}", "Обновите игру: у вас версия {0}, моду нужна {1}", "ゲームを更新してください：現在 {0}、必要なのは {1}", "게임을 업데이트하세요: 현재 {0}, 필요한 버전 {1}", "请更新游戏：当前版本 {0}，模组需要 {1}", "請更新遊戲：目前版本 {0}，模組需要 {1}" } },
        { "Look for a newer version of the mod, and of the game", new[] { "Suche nach einer neueren Version der Mod und des Spiels", "Cherchez une version plus récente du mod et du jeu", "Busca una versión más reciente del mod y del juego", "Cerca una versione più recente della mod e del gioco", "Procure uma versão mais nova do mod e do jogo", "Поищите новую версию мода и игры", "MODとゲームの新しいバージョンを確認してください", "모드와 게임의 새 버전을 확인하세요", "请查看模组和游戏是否有新版本", "請查看模組和遊戲是否有新版本" } },
        { "Details are in BepInEx/LogOutput.log", new[] { "Details stehen in BepInEx/LogOutput.log", "Détails dans BepInEx/LogOutput.log", "Detalles en BepInEx/LogOutput.log", "Dettagli in BepInEx/LogOutput.log", "Detalhes em BepInEx/LogOutput.log", "Подробности в BepInEx/LogOutput.log", "詳細は BepInEx/LogOutput.log を確認してください", "자세한 내용은 BepInEx/LogOutput.log를 확인하세요", "详情见 BepInEx/LogOutput.log", "詳情請見 BepInEx/LogOutput.log" } },
        { "Your game needs an update: it is version {0}, Split Screen needs {1}", new[] { "Das Spiel braucht ein Update: aktuell {0}, Split Screen braucht {1}", "Le jeu doit être mis à jour : version actuelle {0}, Split Screen requiert la {1}", "Hay que actualizar el juego: tienes la {0} y Split Screen necesita la {1}", "Il gioco va aggiornato: versione attuale {0}, Split Screen richiede la {1}", "Atualize o jogo: a versão atual é {0}, o Split Screen precisa da {1}", "Игру нужно обновить: у вас версия {0}, моду Split Screen нужна {1}", "ゲームの更新が必要です：現在 {0}、Split Screenには {1} が必要", "게임 업데이트가 필요합니다: 현재 {0}, Split Screen은 {1} 필요", "游戏需要更新：当前版本 {0}，Split Screen 需要 {1}", "遊戲需要更新：目前版本 {0}，Split Screen 需要 {1}" } },
        { "The mod may not work properly", new[] { "Die Mod funktioniert vielleicht nicht richtig", "Le mod risque de mal fonctionner", "Puede que el mod no funcione bien", "La mod potrebbe non funzionare bene", "O mod pode não funcionar direito", "Мод может работать неправильно", "MODが正しく動作しない可能性があります", "모드가 제대로 작동하지 않을 수 있습니다", "模组可能无法正常运行", "模組可能無法正常運作" } },
        { "Player {0}", new[] { "Spieler {0}", "Joueur {0}", "Jugador {0}", "Giocatore {0}", "Jogador {0}", "Игрок {0}", "プレイヤー{0}", "플레이어 {0}", "玩家{0}", "玩家{0}" } },
        { "Add a Player", new[] { "Spieler hinzufügen", "Ajouter un joueur", "Añadir jugador", "Aggiungi giocatore", "Adicionar jogador", "Добавить игрока", "プレイヤーを追加", "플레이어 추가", "添加玩家", "新增玩家" } },
        { "Add a Player (no free controller)", new[] { "Spieler hinzufügen (kein Controller frei)", "Ajouter un joueur (aucune manette libre)", "Añadir jugador (sin mando libre)", "Aggiungi giocatore (nessun controller libero)", "Adicionar jogador (sem controle livre)", "Добавить игрока (нет свободного геймпада)", "プレイヤーを追加（空きコントローラーなし）", "플레이어 추가 (남는 게임패드 없음)", "添加玩家（没有空闲手柄）", "新增玩家（沒有閒置的控制器）" } },
        { "Remove {0}", new[] { "{0} entfernen", "Retirer {0}", "Quitar a {0}", "Rimuovi {0}", "Remover {0}", "Убрать: {0}", "{0}を外す", "{0} 내보내기", "移除{0}", "移除{0}" } },
        { "Split Screen Options", new[] { "Splitscreen-Optionen", "Options de l’écran partagé", "Opciones de pantalla dividida", "Opzioni schermo condiviso", "Opções de tela dividida", "Настройки разделения экрана", "画面分割の設定", "화면 분할 설정", "分屏选项", "分割畫面選項" } },
        { "Cheats and Fixes", new[] { "Cheats und Hilfen", "Triche et dépannage", "Trucos y arreglos", "Trucchi e correzioni", "Trapaças e correções", "Читы и исправления", "チートと修正", "치트와 문제 해결", "作弊与修复", "作弊與修復" } },
        { "Teleport {0} to {1}", new[] { "{0} zu {1} teleportieren", "Téléporter {0} vers {1}", "Teletransportar a {0} junto a {1}", "Teletrasporta {0} accanto a {1}", "Teleportar {0} até {1}", "Переместить: {0} → {1}", "{0}を{1}の所へ移動", "{0}: {1}에게 순간이동", "将{0}传送到{1}", "將{0}傳送到{1}" } },
        { "When a player dies", new[] { "Wenn ein Spieler stirbt", "Quand un joueur meurt", "Cuando muere un jugador", "Quando un giocatore muore", "Quando um jogador morre", "Когда игрок гибнет", "プレイヤーが倒れたとき", "플레이어가 죽으면", "当玩家死亡时", "當玩家死亡時" } },
        { "Others revive them", new[] { "Andere beleben ihn wieder", "Les autres le relèvent", "Los demás lo reviven", "Gli altri lo rianimano", "Os outros o revivem", "Другие оживляют", "仲間が蘇生", "동료가 살려줌", "由队友复活", "由隊友復活" } },
        { "They return after a while", new[] { "Kommt nach einer Weile zurück", "Il revient après un moment", "Vuelve al cabo de un rato", "Torna dopo un po’", "Volta depois de um tempo", "Возрождается позже", "しばらくして復活", "잠시 후 부활", "一段时间后复活", "一段時間後復活" } },
        { "They return at a bench", new[] { "Kommt an einer Bank zurück", "Il revient sur un banc", "Vuelve en un banco", "Torna su una panchina", "Volta em um banco", "Возрождается на скамейке", "ベンチで復活", "의자에서 부활", "在长椅处复活", "在長椅處復活" } },
        { "Everybody dies", new[] { "Alle sterben", "Tout le monde meurt", "Mueren todos", "Muoiono tutti", "Todos morrem", "Гибнут все", "全員が倒れる", "모두 죽음", "全员死亡", "全員死亡" } },
        { "Rooms that lock for a fight", new[] { "Kampfräume", "Salles de combat", "Salas de combate", "Stanze di battaglia", "Salas de combate", "Закрывающиеся арены", "閉じ込められる戦闘", "잠기는 전투 방", "战斗时封锁的房间", "戰鬥時封鎖的房間" } },
        { "Wait for everybody", new[] { "Auf alle warten", "Attendre tout le monde", "Esperar a todos", "Aspetta tutti", "Esperar todos", "Ждать всех", "全員を待つ", "모두 기다리기", "等待所有人", "等待所有人" } },
        { "Bring everybody", new[] { "Alle mitbringen", "Amener tout le monde", "Traer a todos", "Porta tutti", "Trazer todos", "Переносить всех", "全員を連れてくる", "모두 데려오기", "带上所有人", "帶上所有人" } },
        { "Tougher enemies", new[] { "Stärkere Gegner", "Ennemis renforcés", "Enemigos más duros", "Nemici più forti", "Inimigos mais fortes", "Усиленные враги", "敵の強化", "적 강화", "敌人强化", "敵人強化" } },
        { "Off", new[] { "Aus", "Non", "Desactivado", "Off", "Desligado", "Выкл", "オフ", "꺼짐", "关闭", "關閉" } },
        { "On", new[] { "Ein", "Oui", "Activado", "On", "Ligado", "Вкл", "オン", "켜짐", "开启", "開啟" } },
        { "Light", new[] { "Leicht", "Léger", "Leve", "Leggero", "Leve", "Слабо", "弱", "약간", "轻度", "輕度" } },
        { "Normal", new[] { "Normal", "Normal", "Normal", "Normale", "Normal", "Обычно", "標準", "보통", "普通", "普通" } },
        { "Hard", new[] { "Schwer", "Fort", "Difícil", "Difficile", "Difícil", "Сильно", "強", "강하게", "困难", "困難" } },
        { "Leaving a room", new[] { "Raum verlassen", "Quitter une salle", "Salir de una sala", "Uscire da una stanza", "Sair de uma sala", "Выход из комнаты", "部屋の移動", "방 나가기", "离开房间", "離開房間" } },
        { "All together", new[] { "Alle zusammen", "Tous ensemble", "Todos juntos", "Tutti insieme", "Todos juntos", "Все вместе", "全員そろって", "모두 함께", "一起离开", "一起離開" } },
        { "The first one decides", new[] { "Der Erste entscheidet", "Le premier décide", "Decide el primero", "Decide il primo", "O primeiro decide", "Решает первый", "最初の人が決める", "먼저 간 사람이 결정", "先到者决定", "先到者決定" } },
        { "Split the camera", new[] { "Kamera teilen", "Diviser la caméra", "Dividir la cámara", "Dividi la visuale", "Dividir a câmera", "Разделять камеру", "カメラを分割", "카메라 분할", "分割镜头", "分割鏡頭" } },
        { "Dividing line", new[] { "Trennlinie", "Ligne de séparation", "Línea divisoria", "Linea di divisione", "Linha divisória", "Линия раздела", "分割線", "분할선", "分割线", "分割線" } },
        { "Diagonal", new[] { "Diagonal", "Diagonale", "Diagonal", "Diagonale", "Diagonal", "Диагональная", "斜め", "대각선", "斜线", "斜線" } },
        { "Straight", new[] { "Gerade", "Droite", "Recta", "Dritta", "Reta", "Прямая", "まっすぐ", "직선", "直线", "直線" } },
        { "Zoom out automatically", new[] { "Automatisch herauszoomen", "Dézoom automatique", "Alejar automáticamente", "Zoom indietro automatico", "Afastar automaticamente", "Автоматически отдалять", "自動ズームアウト", "자동 줌아웃", "自动缩小画面", "自動縮小畫面" } },
        { "Player colours", new[] { "Spielerfarben", "Couleurs des joueurs", "Colores de los jugadores", "Colori dei giocatori", "Cores dos jogadores", "Цвета игроков", "プレイヤーの色", "플레이어 색상", "玩家颜色", "玩家顏色" } },
        { "Player 1 uses keyboard only", new[] { "Spieler 1 nutzt nur die Tastatur", "Joueur 1 au clavier uniquement", "Jugador 1 solo con teclado", "Giocatore 1 solo con tastiera", "Jogador 1 usa só o teclado", "Игрок 1 только на клавиатуре", "プレイヤー1はキーボードのみ", "플레이어 1은 키보드만 사용", "玩家1仅用键盘", "玩家1僅用鍵盤" } },
        { " (no free controller)", new[] { " (kein Controller frei)", " (aucune manette libre)", " (sin mando libre)", " (nessun controller libero)", " (sem controle livre)", " (нет свободного геймпада)", "（空きコントローラーなし）", " (남는 게임패드 없음)", "（没有空闲手柄）", "（沒有閒置的控制器）" } },
        { "Back", new[] { "Zurück", "Retour", "Atrás", "Indietro", "Voltar", "Назад", "戻る", "뒤로", "返回", "返回" } },
        { "Red", new[] { "Rot", "Rouge", "Rojo", "Rosso", "Vermelho", "Красный", "赤", "빨강", "红色", "紅色" } },
        { "Orange", new[] { "Orange", "Orange", "Naranja", "Arancione", "Laranja", "Оранжевый", "オレンジ", "주황", "橙色", "橙色" } },
        { "Gold", new[] { "Gold", "Or", "Dorado", "Oro", "Dourado", "Золотой", "金", "금색", "金色", "金色" } },
        { "Lime", new[] { "Limette", "Citron vert", "Lima", "Lime", "Lima", "Лаймовый", "黄緑", "연두", "黄绿色", "黃綠色" } },
        { "Green", new[] { "Grün", "Vert", "Verde", "Verde", "Verde", "Зелёный", "緑", "초록", "绿色", "綠色" } },
        { "Teal", new[] { "Türkis", "Turquoise", "Turquesa", "Turchese", "Turquesa", "Бирюзовый", "青緑", "청록", "蓝绿色", "藍綠色" } },
        { "Blue", new[] { "Blau", "Bleu", "Azul", "Blu", "Azul", "Синий", "青", "파랑", "蓝色", "藍色" } },
        { "Purple", new[] { "Lila", "Violet", "Morado", "Viola", "Roxo", "Фиолетовый", "紫", "보라", "紫色", "紫色" } },
        { "Pink", new[] { "Pink", "Rose", "Rosa", "Rosa", "Rosa", "Розовый", "ピンク", "분홍", "粉色", "粉紅色" } },
        { "Grey", new[] { "Grau", "Gris", "Gris", "Grigio", "Cinza", "Серый", "灰色", "회색", "灰色", "灰色" } },
        { "Split Screen {0} is out. Please update the mod", new[] { "Split Screen {0} ist da. Bitte aktualisiere die Mod", "Split Screen {0} est sorti. Mettez le mod à jour", "Ya está disponible Split Screen {0}. Actualiza el mod", "È uscito Split Screen {0}. Aggiorna la mod", "O Split Screen {0} saiu. Atualize o mod", "Вышла версия Split Screen {0}. Обновите мод", "Split Screen {0}が公開されました。MODを更新してください", "Split Screen {0} 버전이 나왔습니다. 모드를 업데이트하세요", "Split Screen {0}已发布，请更新模组", "Split Screen {0}已發布，請更新模組" } },
        { "Run the installer again, or get it from {0}", new[] { "Starte den Installer erneut oder hol ihn dir von {0}", "Relancez l’installateur ou téléchargez-le sur {0}", "Vuelve a ejecutar el instalador o descárgalo en {0}", "Esegui di nuovo l’installer o scaricalo da {0}", "Execute o instalador de novo ou baixe-o em {0}", "Запустите установщик снова или скачайте с {0}", "インストーラーを再実行するか、{0}から入手してください", "설치 프로그램을 다시 실행하거나 {0}에서 받으세요", "重新运行安装程序，或从{0}下载", "重新執行安裝程式，或從{0}下載" } },
        { "{0} needs two masks to help {1}", new[] { "{0} braucht zwei Masken, um {1} zu helfen", "{0} a besoin de deux masques pour aider {1}", "{0} necesita dos máscaras para ayudar a {1}", "{0} ha bisogno di due maschere per aiutare {1}", "{0} precisa de duas máscaras para ajudar {1}", "{0}: нужны две маски, чтобы помочь ({1})", "{1}を助けるには{0}の仮面が2つ必要", "{0}: {1} 구조에 가면 2개 필요", "{0}需要两个面具才能救助{1}", "{0}需要兩個面具才能救助{1}" } },
        { "{0} shares their masks with {1}", new[] { "{0} teilt Masken mit {1}", "{0} partage ses masques avec {1}", "{0} comparte sus máscaras con {1}", "{0} condivide le maschere con {1}", "{0} divide as máscaras com {1}", "Передача масок: {0} → {1}", "{0}が{1}に仮面を分けています", "{0}: {1}에게 가면을 나눠주는 중", "{0}正在与{1}分享面具", "{0}正在與{1}分享面具" } },
        { "{0} is down", new[] { "{0} ist am Boden", "{0} est à terre", "{0} ha caído", "{0} è a terra", "{0} caiu", "{0} без сознания", "{0}がダウン中", "{0} 쓰러짐", "{0}倒下了", "{0}倒下了" } },
        { "Hold Up: share your masks with {0}", new[] { "Nach oben halten: Teile deine Masken mit {0}", "Maintenez Haut : partagez vos masques avec {0}", "Mantén Arriba: comparte tus máscaras con {0}", "Tieni premuto Su: condividi le maschere con {0}", "Segure Cima: divida suas máscaras com {0}", "Удерживайте «вверх»: поделиться масками ({0})", "上を長押し：{0}に仮面を分ける", "위 방향 길게 누르기: {0}에게 가면 나누기", "按住“上”键：与{0}分享面具", "按住「上」鍵：與{0}分享面具" } },
        { "{0} waits for the others before the fight", new[] { "{0} wartet vor dem Kampf auf die anderen", "{0} attend les autres avant le combat", "{0} espera a los demás antes del combate", "{0} aspetta gli altri prima della battaglia", "{0} espera os outros antes da luta", "{0}: ждёт остальных перед боем", "{0}が戦闘前に仲間を待っています", "{0}: 전투 전에 동료를 기다리는 중", "{0}正在等待队友一起战斗", "{0}正在等待隊友一起戰鬥" } },
        { "{0} wait for the others before the fight", new[] { "{0} warten vor dem Kampf auf die anderen", "{0} attendent les autres avant le combat", "{0} esperan a los demás antes del combate", "{0} aspettano gli altri prima della battaglia", "{0} esperam os outros antes da luta", "{0}: ждут остальных перед боем", "{0}が戦闘前に仲間を待っています", "{0}: 전투 전에 동료를 기다리는 중", "{0}正在等待队友一起战斗", "{0}正在等待隊友一起戰鬥" } },
        { "{0} wait in different places", new[] { "{0} warten an verschiedenen Orten", "{0} attendent à des endroits différents", "{0} esperan en lugares distintos", "{0} aspettano in posti diversi", "{0} esperam em lugares diferentes", "{0}: ждут в разных местах", "{0}が別々の場所で待っています", "{0}: 서로 다른 곳에서 대기 중", "{0}正在不同地点等待", "{0}正在不同地點等待" } },
        { "{0} wait at different exits", new[] { "{0} warten an verschiedenen Ausgängen", "{0} attendent à des sorties différentes", "{0} esperan en salidas distintas", "{0} aspettano a uscite diverse", "{0} esperam em saídas diferentes", "{0}: ждут у разных выходов", "{0}が別々の出口で待っています", "{0}: 서로 다른 출구에서 대기 중", "{0}正在不同出口等待", "{0}正在不同出口等待" } },
        { "{0} wait at the exit", new[] { "{0} warten am Ausgang", "{0} attendent à la sortie", "{0} esperan en la salida", "{0} aspettano all’uscita", "{0} esperam na saída", "{0}: ждут у выхода", "{0}が出口で待っています", "{0}: 출구에서 대기 중", "{0}正在出口等待", "{0}正在出口等待" } },
        { "{0} waits at the exit", new[] { "{0} wartet am Ausgang", "{0} attend à la sortie", "{0} espera en la salida", "{0} aspetta all’uscita", "{0} espera na saída", "{0}: ждёт у выхода", "{0}が出口で待っています", "{0}: 출구에서 대기 중", "{0}正在出口等待", "{0}正在出口等待" } },
        { "Players {0}", new[] { "Spieler {0}", "Joueurs {0}", "Jugadores {0}", "Giocatori {0}", "Jogadores {0}", "Игроки {0}", "プレイヤー{0}", "플레이어 {0}", "玩家{0}", "玩家{0}" } },
        { "Jump: go back", new[] { "Springen: zurück", "Sauter : revenir", "Saltar: volver", "Salto: torna indietro", "Pulo: voltar", "Прыжок: вернуться", "ジャンプ：戻る", "점프: 돌아가기", "跳跃：返回", "跳躍：返回" } },
        { "{0} has lost their controller. Press Start on any free one", new[] { "{0} hat den Controller verloren. Drücke Start auf einem freien", "{0} a perdu sa manette. Appuyez sur Start sur une manette libre", "{0} ha perdido su mando. Pulsa Start en uno libre", "{0} ha perso il controller. Premi Start su uno libero", "O controle de {0} desconectou. Pressione Start em um livre", "{0}: геймпад отключён. Нажмите Start на свободном", "{0}のコントローラーが切断されました。空いているコントローラーでStartを押してください", "{0}의 게임패드 연결이 끊겼습니다. 남는 게임패드에서 Start를 누르세요", "{0}的手柄已断开。请在任一空闲手柄上按Start", "{0}的控制器已中斷連線。請在任一閒置的控制器上按Start" } },
        { "Waiting for the controller of {0}", new[] { "Warte auf den Controller von {0}", "En attente de la manette de {0}", "Esperando el mando de {0}", "In attesa del controller di {0}", "Esperando o controle de {0}", "Ожидание геймпада: {0}", "{0}のコントローラーを待っています", "{0}의 게임패드를 기다리는 중", "正在等待{0}的手柄", "正在等待{0}的控制器" } },
    };
}
