namespace Ms2.Formats.World;

/// <summary>
/// Our own texts of the phone pages of the npc shop, the black market, the trade, the party search, the guild, the mail and the world map,
/// of the menu after a held finger, of the first start (the setup's status lines, the help, the line about the size) and of the windows
/// used with a gamepad, in the languages beside English (<see cref="GameStrings.OwnFlashText"/>) and Korean (<see cref="OwnKoreanText"/>),
/// by string folder; Chinese has every text of ours (<see cref="OwnChineseText"/> has the rest). A language's table takes them
/// where neither its data nor a translation file has the key.
/// </summary>
public static class OwnPhoneText
{
    static readonly string[] Keys =
    {
        "bag_merets", "bag_more", "bag_choose", "bag_this_one", "bag_equipped", "bag_only_equipped",
        "bag_preview", "bag_link", "bag_guide", "touch_main", "touch_other", "shop_not_now",
        "shop_wait", "shop_price_changed", "shop_price", "shop_total", "shop_you_get",
        "shop_your_money", "shop_take", "shop_try_on", "shop_recipe", "shop_empty", "shop_none_found",
        "shop_restocks", "shop_time_days", "shop_time_hours", "shop_time_minutes", "shop_locked",
        "pad_ok", "pad_no", "pad_close", "pad_back", "pad_restock", "pad_take", "pad_track", "pad_untrack", "pad_boss", "pad_portal", "pad_type",
        "pad_change", "pad_choose", "pad_more", "pad_move", "pad_put", "pad_tabs", "pad_categories", "pad_window", "pad_mark", "pad_unmark",
        "market_own", "market_not_taken",
        "trade_open", "trade_changed", "trade_they_changed", "trade_mine_locked", "trade_both_first",
        "trade_mesos", "trade_put_in", "trade_take_back", "trade_is_in", "trade_open_bag",
        "party_listed",
        "guild_choose", "guild_none", "guild_no_right", "guild_memo",
        "mail_wait", "mail_tick_first", "mail_no_ticks", "mail_first_page", "mail_last_page", "mail_no_answer", "mail_nothing_inside", "mail_offer_runs",
        "map_show", "map_locate", "map_finds", "map_taxi", "map_air_taxi", "map_boss", "map_portal",
        "community_more", "quest_track", "bag_not_now", "skill_not_now",
        "touch_help_page", "touch_help_potion", "touch_help_menu", "scale_set", "scale_keep", "scale_classic",
        "setup_checking", "setup_ui", "setup_movies", "setup_translating", "setup_compiling", "setup_machine",
        "setup_layouts", "setup_images", "setup_npcs", "setup_players", "setup_lamps", "setup_done",
        "setup_graphics", "setup_opening", "setup_field", "setup_frames",
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Languages = new Dictionary<string, IReadOnlyDictionary<string, string>>
    {
        ["de"] = Rows(
            "Merets", "Mehr", "Wähle einen Gegenstand", "Dieser hier", "Angelegt",
            "Nur beim angelegten", "Vorschau", "Im Chat zeigen", "Hilfe", "Hauptaktion",
            "Andere Aktion", "Im Moment nicht möglich.", "Einen Moment bitte.", "Der Preis hat sich geändert. Bitte sieh noch einmal nach.",
            "Preis", "Summe", "Du erhältst", "Du hast", "OK",
            "Anprobieren", "Rezept", "Hier ist nichts.", "Nichts gefunden.", "Bald neue Waren",
            "Neue Waren: {0} T {1} Std", "Neue Waren: {0} Std {1} Min", "Neue Waren: {0} Min", "Dieser Gegenstand ist gesperrt.",
            "OK", "Nein", "Schließen", "Zurück", "Jetzt neue Waren holen?", "Herausnehmen", "Verfolgen", "Nicht mehr verfolgen", "Bossbeute", "Durch das Portal gehen", "Schreiben",
            "Ändern", "Wählen", "Mehr", "Aufnehmen", "Hier ablegen", "Reiter", "Kategorien", "Nächstes Fenster", "Markieren", "Markierung aufheben",
            "Meine Angebote", "Dieser Gegenstand kann nicht auf dem Schwarzmarkt verkauft werden.",
            "Noch nicht gesperrt", "Geändert. Sieh nach", "Das andere Angebot hat sich geändert. Bitte sieh noch einmal nach.",
            "Dein Angebot ist gesperrt.", "Erst müssen beide Seiten ihr Angebot sperren.", "Wie viele Mesos?", "Hineinlegen",
            "Zurücknehmen", "Dieser Gegenstand liegt schon im Handel.", "Tasche öffnen",
            "Entferne zuerst deinen Eintrag, um ihn zu ändern.",
            "Wähle etwas aus der Liste.", "Hier ist noch nichts.", "Dein Gildenrang erlaubt das nicht.", "Meine Notiz",
            "Einen Moment, die letzte Anfrage ist noch nicht beantwortet.", "Hake zuerst Briefe an.", "Hier kann kein Brief angehakt werden.", "Das ist die erste Seite.", "Das ist die letzte Seite.", "Auf diesen Brief kann man nicht antworten.", "Es gibt nichts abzuholen.", "Ein Angebot kann gelöscht werden, wenn es gekauft oder abgelaufen ist.",
            "Zeigen: {0}", "Mein Standort", "Suchergebnisse", "Taxi nehmen", "Air-Taxi ({0})", "Bossbeute", "Portal betreten",
            "Mehr", "Verfolgen", "Im Moment nicht möglich", "Im Moment nicht möglich.",
            "Wische über die Fähigkeiten, um umzublättern.", "Halte den Trankknopf für den zweiten Gegenstand.", "Tippe für alles andere auf das Menüsymbol.", "Oberfläche für deinen Bildschirm auf {0} % eingestellt ({1} -> {2}).", "Behalten", "100 % verwenden",
            "UI-Code wird geprüft", "Die Oberfläche wird aus deinen Spieldateien erstellt (erster Start mit diesen Dateien)...", "UI-Filme werden gelesen", "UI-Code wird übersetzt", "UI-Code wird kompiliert", "UI-Code wird für dieses Gerät kompiliert",
            "UI-Layouts werden gelesen", "UI-Bilder werden gelesen", "NPC-Animationen werden vorbereitet", "Charakteranimationen werden vorbereitet", "Straßenlampen werden gelesen", "Fertig", "Die Grafik wird für dieses Gerät vorbereitet (einmalig)...", "Die Fenster des Spiels werden geöffnet", "Das Gebiet wird geladen", "Die Grafik des Gebiets wird kompiliert: bisher {0} Bilder"),
        ["pt"] = Rows(
            "Merets", "Mais", "Escolha um item", "Este", "Equipado",
            "Só no equipado", "Prévia", "Mostrar no chat", "Guia", "Ação principal",
            "Outra ação", "Não é possível agora.", "Um momento, por favor.", "O preço mudou. Confira de novo.",
            "Preço", "Total", "Você recebe", "Você tem", "OK",
            "Experimentar", "Receita", "Nada aqui.", "Nada encontrado.", "Novos itens em breve",
            "Novos itens: {0} d {1} h", "Novos itens: {0} h {1} min", "Novos itens: {0} min", "Este item está bloqueado.",
            "OK", "Não", "Fechar", "Voltar", "Buscar novos itens agora?", "Retirar", "Acompanhar", "Parar de acompanhar", "Recompensas do chefe", "Atravessar o portal", "Escrever",
            "Alterar", "Escolher", "Mais", "Pegar", "Colocar aqui", "Abas", "Categorias", "Próxima janela", "Marcar", "Desmarcar",
            "Meus anúncios", "Este item não pode ser vendido no Mercado Negro.",
            "Ainda não travado", "Mudou. Veja de novo", "A outra oferta mudou. Confira de novo.",
            "Sua oferta está travada.", "Primeiro os dois lados precisam travar.", "Quantos mesos?", "Colocar",
            "Retirar", "Este item já está na troca.", "Abrir a bolsa",
            "Remova o seu anúncio primeiro para alterá-lo.",
            "Escolha algo na lista.", "Ainda não há nada aqui.", "O seu cargo na guilda não permite isso.", "Minha nota",
            "Um momento, o último pedido ainda não foi respondido.", "Marque cartas primeiro.", "Nenhuma carta aqui pode ser marcada.", "Esta é a primeira página.", "Esta é a última página.", "Esta carta não aceita resposta.", "Não há nada para receber.", "Uma oferta pode ser excluída depois de comprada ou encerrada.",
            "Mostrar: {0}", "Minha posição", "Resultados da busca", "Pegar o táxi", "Táxi aéreo ({0})", "Recompensas do chefe", "Entrar no portal",
            "Mais", "Acompanhar", "Não é possível agora", "Não é possível agora.",
            "Deslize sobre as habilidades para virar a página.", "Segure o botão da poção para o segundo item.", "Toque no ícone do menu para todo o resto.", "Interface ajustada para {0}% na sua tela ({1} -> {2}).", "Manter", "Usar 100%",
            "Verificando o código da interface", "Criando a interface com os arquivos do seu jogo (primeira vez com estes arquivos)...", "Lendo os filmes da interface", "Convertendo o código da interface", "Compilando o código da interface", "Compilando o código da interface para este dispositivo",
            "Lendo os layouts da interface", "Lendo as imagens da interface", "Preparando as animações dos NPCs", "Preparando as animações dos personagens", "Lendo os postes de luz", "Pronto", "Preparando os gráficos para este dispositivo (só uma vez)...", "Abrindo as janelas do jogo", "Carregando o mapa", "Compilando os gráficos do mapa: {0} quadros até agora"),
        ["fr"] = Rows(
            "Merets", "Plus", "Choisis un objet", "Celui-ci", "Équipé",
            "Seulement sur l'objet équipé", "Aperçu", "Montrer dans le chat", "Guide", "Action principale",
            "Autre action", "Impossible pour le moment.", "Un instant, s'il te plaît.", "Le prix a changé. Vérifie-le à nouveau.",
            "Prix", "Total", "Tu reçois", "Tu as", "OK",
            "Essayer", "Recette", "Il n'y a rien ici.", "Aucun résultat.", "Bientôt du nouveau",
            "Nouveautés : {0} j {1} h", "Nouveautés : {0} h {1} min", "Nouveautés : {0} min", "Cet objet est verrouillé.",
            "OK", "Non", "Fermer", "Retour", "Renouveler les articles maintenant ?", "Retirer", "Suivre", "Ne plus suivre", "Récompenses du boss", "Passer le portail", "Écrire",
            "Modifier", "Choisir", "Plus", "Prendre", "Poser ici", "Onglets", "Catégories", "Fenêtre suivante", "Cocher", "Décocher",
            "Mes annonces", "Cet objet ne peut pas être vendu au marché noir.",
            "Pas encore verrouillé", "Changé. Vérifie", "L'autre offre a changé. Vérifie-la à nouveau.",
            "Ton offre est verrouillée.", "Les deux côtés doivent d'abord verrouiller leur offre.", "Combien de mesos ?", "Déposer",
            "Reprendre", "Cet objet est déjà dans l'échange.", "Ouvrir le sac",
            "Retire d'abord ton annonce pour la modifier.",
            "Choisis quelque chose dans la liste.", "Il n'y a encore rien ici.", "Ton rang dans la guilde ne le permet pas.", "Ma note",
            "Un instant, la dernière demande n'a pas encore reçu de réponse.", "Coche d'abord des lettres.", "Aucune lettre ne peut être cochée ici.", "C'est la première page.", "C'est la dernière page.", "On ne peut pas répondre à cette lettre.", "Il n'y a rien à récupérer.", "Une offre peut être supprimée une fois achetée ou terminée.",
            "Afficher : {0}", "Ma position", "Résultats de la recherche", "Prendre le taxi", "Taxi aérien ({0})", "Récompenses du boss", "Entrer dans le portail",
            "Plus", "Suivre", "Impossible pour le moment", "Impossible pour le moment.",
            "Glisse sur les compétences pour changer de page.", "Maintiens le bouton de potion pour le second objet.", "Touche l'icône du menu pour tout le reste.", "Interface réglée sur {0} % pour ton écran ({1} -> {2}).", "Garder", "Utiliser 100 %",
            "Vérification du code de l'interface", "Création de l'interface à partir de vos fichiers du jeu (premier lancement avec ces fichiers)...", "Lecture des animations de l'interface", "Conversion du code de l'interface", "Compilation du code de l'interface", "Compilation du code de l'interface pour cet appareil",
            "Lecture des mises en page de l'interface", "Lecture des images de l'interface", "Préparation des animations des PNJ", "Préparation des animations des personnages", "Lecture des lampadaires", "Terminé", "Préparation des graphismes pour cet appareil (une seule fois)...", "Ouverture des fenêtres du jeu", "Chargement de la carte", "Compilation des graphismes de la carte : {0} images pour l'instant"),
        ["es"] = Rows(
            "Merets", "Más", "Elige un objeto", "Este", "Equipado",
            "Solo en el equipado", "Vista previa", "Mostrar en el chat", "Guía", "Acción principal",
            "Otra acción", "Ahora no es posible.", "Un momento, por favor.", "El precio ha cambiado. Compruébalo de nuevo.",
            "Precio", "Total", "Recibes", "Tienes", "OK",
            "Probar", "Receta", "Aquí no hay nada.", "No se encontró nada.", "Pronto habrá novedades",
            "Novedades: {0} d {1} h", "Novedades: {0} h {1} min", "Novedades: {0} min", "Este objeto está bloqueado.",
            "OK", "No", "Cerrar", "Volver", "¿Traer artículos nuevos ahora?", "Sacar", "Seguir", "Dejar de seguir", "Recompensas del jefe", "Cruzar el portal", "Escribir",
            "Cambiar", "Elegir", "Más", "Coger", "Dejar aquí", "Pestañas", "Categorías", "Ventana siguiente", "Marcar", "Desmarcar",
            "Mis anuncios", "Este objeto no se puede vender en el mercado negro.",
            "Aún sin bloquear", "Ha cambiado. Revísala", "La otra oferta ha cambiado. Revísala de nuevo.",
            "Tu oferta está bloqueada.", "Primero ambos lados deben bloquear su oferta.", "¿Cuántos mesos?", "Poner",
            "Retirar", "Este objeto ya está en el intercambio.", "Abrir la bolsa",
            "Retira primero tu anuncio para cambiarlo.",
            "Elige algo de la lista.", "Aquí todavía no hay nada.", "Tu rango en el gremio no lo permite.", "Mi nota",
            "Un momento, la última petición aún no tiene respuesta.", "Marca cartas primero.", "Aquí no se puede marcar ninguna carta.", "Esta es la primera página.", "Esta es la última página.", "No se puede responder a esta carta.", "No hay nada que recoger.", "Una oferta se puede borrar cuando se ha comprado o ha terminado.",
            "Mostrar: {0}", "Mi posición", "Resultados de la búsqueda", "Tomar el taxi", "Taxi aéreo ({0})", "Recompensas del jefe", "Entrar en el portal",
            "Más", "Seguir", "Ahora no es posible", "Ahora no es posible.",
            "Desliza sobre las habilidades para pasar de página.", "Mantén pulsado el botón de poción para el segundo objeto.", "Toca el icono del menú para todo lo demás.", "Interfaz ajustada al {0} % para tu pantalla ({1} -> {2}).", "Conservar", "Usar 100 %",
            "Comprobando el código de la interfaz", "Creando la interfaz con los archivos de tu juego (primer inicio con estos archivos)...", "Leyendo las animaciones de la interfaz", "Convirtiendo el código de la interfaz", "Compilando el código de la interfaz", "Compilando el código de la interfaz para este dispositivo",
            "Leyendo los diseños de la interfaz", "Leyendo las imágenes de la interfaz", "Preparando las animaciones de los PNJ", "Preparando las animaciones de los personajes", "Leyendo las farolas", "Listo", "Preparando los gráficos para este dispositivo (solo una vez)...", "Abriendo las ventanas del juego", "Cargando el mapa", "Compilando los gráficos del mapa: {0} fotogramas hasta ahora"),
        ["cn"] = Rows(OwnChineseText.Rows,
            "蘑菇币", "更多", "请选择道具", "此道具", "已装备",
            "仅限已装备的道具", "预览", "发送到聊天", "指南", "主要操作",
            "其他操作", "现在无法进行。", "请稍候。", "价格已变更，请重新确认。",
            "价格", "合计", "获得", "持有", "确定",
            "试穿", "配方", "这里没有道具。", "没有搜索结果。", "新商品即将到货",
            "新商品：{0}天{1}小时后", "新商品：{0}小时{1}分钟后", "新商品：{0}分钟后", "此道具已锁定。",
            "确定", "否", "关闭", "返回", "现在刷新商品吗？", "取出", "追踪", "取消追踪", "首领奖励", "通过传送门", "输入",
            "更改", "选择", "更多", "拿起", "放在这里", "标签", "分类", "下一个窗口", "勾选", "取消勾选",
            "我的商品", "此道具无法在黑市出售。",
            "尚未锁定", "已变更，请重新确认", "对方的物品已变更。请重新确认。",
            "我的物品已锁定。", "双方都需要先锁定。", "要放入多少金币？", "放入",
            "取回", "此道具已在交易中。", "打开背包",
            "请先删除登记再修改。",
            "请从列表中选择。", "这里还没有内容。", "您的公会等级无法进行此操作。", "我的备注",
            "请稍候，上一个请求尚未得到答复。", "请先勾选邮件。", "这里没有可以勾选的邮件。", "这是第一页。", "这是最后一页。", "此邮件无法回复。", "没有可领取的物品。", "商品售出或到期后才能删除。",
            "显示：{0}", "我的位置", "搜索结果", "乘坐出租车", "空中快线（{0}）", "首领奖励", "进入传送门",
            "更多", "追踪", "现在无法进行", "现在无法进行。",
            "在技能上滑动即可翻页。", "长按药水按钮可使用第二个道具。", "其他功能请点按菜单图标。", "已根据您的屏幕将界面大小设为{0}%（{1} -> {2}）。", "保留", "使用100%",
            "正在检查界面代码", "正在用客户端文件制作界面（首次启动）...", "正在读取界面动画", "正在转换界面代码", "正在编译界面代码", "正在为此设备编译界面代码",
            "正在读取界面布局", "正在读取界面图片", "正在准备NPC动作", "正在准备角色动作", "正在读取路灯", "完成", "正在为此设备准备画面（仅一次）...", "正在打开游戏窗口", "正在载入地图", "正在编译地图画面：已完成{0}帧"),
        ["jp"] = Rows(
            "メレット", "その他", "アイテムを選んでください", "このアイテム", "装備中",
            "装備中のものだけ", "プレビュー", "チャットに表示", "ガイド", "メイン操作",
            "その他の操作", "今はできません。", "少々お待ちください。", "価格が変わりました。もう一度確認してください。",
            "価格", "合計", "受け取る金額", "所持金", "OK",
            "試着", "レシピ", "何もありません。", "見つかりませんでした。", "まもなく新商品入荷",
            "新商品：{0}日{1}時間後", "新商品：{0}時間{1}分後", "新商品：{0}分後", "このアイテムはロックされています。",
            "OK", "いいえ", "閉じる", "戻る", "今すぐ商品を入れ替えますか？", "取り出す", "追跡", "追跡をやめる", "ボスの報酬", "ポータルを通る", "入力",
            "変更", "選択", "その他", "持つ", "ここに置く", "タブ", "分類", "次のウィンドウ", "チェック", "チェックを外す",
            "出品中", "このアイテムはブラックマーケットに出品できません。",
            "まだロックしていません", "変更あり。再確認してください", "相手の内容が変わりました。もう一度確認してください。",
            "自分の内容はロック中です。", "先に両方がロックする必要があります。", "メルをいくら入れますか？", "入れる",
            "戻す", "このアイテムはすでに取引に入っています。", "カバンを開く",
            "変更するには、先に登録を削除してください。",
            "リストから選んでください。", "まだ何もありません。", "ギルドでの階級ではできません。", "自分のメモ",
            "少々お待ちください。前の要求の返事がまだです。", "先に手紙をチェックしてください。", "ここにはチェックできる手紙がありません。", "最初のページです。", "最後のページです。", "この手紙には返信できません。", "受け取るものがありません。", "広告は購入後か期限切れ後に削除できます。",
            "表示：{0}", "現在地", "検索結果", "タクシーに乗る", "エアタクシー（{0}）", "ボスの報酬", "ポータルに入る",
            "その他", "追跡", "今はできません", "今はできません。",
            "スキルの上をフリックするとページが変わります。", "ポーションボタンを長押しすると2つ目のアイテムを使えます。", "その他の機能はメニューアイコンをタップしてください。", "画面に合わせてUIの大きさを{0}%にしました（{1} -> {2}）。", "このまま", "100%にする",
            "UIコードを確認中", "ゲームファイルからUIを作成中（このファイルでの初回起動）...", "UIムービーを読み込み中", "UIコードを変換中", "UIコードをコンパイル中", "この端末用にUIコードをコンパイル中",
            "UIレイアウトを読み込み中", "UI画像を読み込み中", "NPCの動きを準備中", "キャラクターの動きを準備中", "街灯を読み込み中", "完了", "この端末用にグラフィックを準備中（初回のみ）...", "ゲームのウィンドウを開いています", "マップを読み込み中", "マップのグラフィックをコンパイル中：現在{0}フレーム"),
    };

    static Dictionary<string, string> Rows(IReadOnlyDictionary<string, string> more, params string[] words)
    {
        var rows = Rows(words);
        foreach (var (key, text) in more) rows.Add(key, text);
        return rows;
    }

    static Dictionary<string, string> Rows(params string[] words)
    {
        if (words.Length != Keys.Length) throw new ArgumentException("a language has another number of texts than there are keys");
        var rows = new Dictionary<string, string>();
        for (int i = 0; i < Keys.Length; i++) rows["$s_ms2godot_" + Keys[i]] = words[i];
        return rows;
    }
}
