namespace Ms2.Formats.World;

/// <summary>
/// Our own texts of the phone pages of the npc shop, the black market, the trade, the party search and the guild, of the menu after a held finger and of the windows used with a gamepad, in the languages beside English
/// (<see cref="GameStrings.OwnFlashText"/>) and Korean (<see cref="OwnKoreanText"/>), by string folder; Chinese has every text of ours
/// (<see cref="OwnChineseText"/>). A language's table takes them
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
        "mail_wait", "mail_first_page", "mail_last_page",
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
            "Einen Moment, die letzte Anfrage ist noch nicht beantwortet.", "Das ist die erste Seite.", "Das ist die letzte Seite."),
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
            "Um momento, o último pedido ainda não foi respondido.", "Esta é a primeira página.", "Esta é a última página."),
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
            "Un instant, la dernière demande n'a pas encore reçu de réponse.", "C'est la première page.", "C'est la dernière page."),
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
            "Un momento, la última petición aún no tiene respuesta.", "Esta es la primera página.", "Esta es la última página."),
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
            "请稍候，上一个请求尚未处理完。", "这是第一页。", "这是最后一页。"),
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
            "少々お待ちください。前の操作の返事がまだ届いていません。", "最初のページです。", "最後のページです。"),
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
