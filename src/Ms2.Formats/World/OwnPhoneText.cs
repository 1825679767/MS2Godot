namespace Ms2.Formats.World;

/// <summary>
/// Our own texts of the phone pages of the npc shop and the black market and of the menu after a held finger, in the languages beside English
/// (<see cref="GameStrings.OwnFlashText"/>) and Korean (<see cref="OwnKoreanText"/>), by string folder. A language's table takes them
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
        "market_own", "market_not_taken",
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
            "Meine Angebote", "Dieser Gegenstand kann nicht auf dem Schwarzmarkt verkauft werden."),
        ["pt"] = Rows(
            "Merets", "Mais", "Escolha um item", "Este", "Equipado",
            "Só no equipado", "Prévia", "Mostrar no chat", "Guia", "Ação principal",
            "Outra ação", "Não é possível agora.", "Um momento, por favor.", "O preço mudou. Confira de novo.",
            "Preço", "Total", "Você recebe", "Você tem", "OK",
            "Experimentar", "Receita", "Nada aqui.", "Nada encontrado.", "Novos itens em breve",
            "Novos itens: {0} d {1} h", "Novos itens: {0} h {1} min", "Novos itens: {0} min", "Este item está bloqueado.",
            "Meus anúncios", "Este item não pode ser vendido no Mercado Negro."),
        ["fr"] = Rows(
            "Merets", "Plus", "Choisis un objet", "Celui-ci", "Équipé",
            "Seulement sur l'objet équipé", "Aperçu", "Montrer dans le chat", "Guide", "Action principale",
            "Autre action", "Impossible pour le moment.", "Un instant, s'il te plaît.", "Le prix a changé. Vérifie-le à nouveau.",
            "Prix", "Total", "Tu reçois", "Tu as", "OK",
            "Essayer", "Recette", "Il n'y a rien ici.", "Aucun résultat.", "Bientôt du nouveau",
            "Nouveautés : {0} j {1} h", "Nouveautés : {0} h {1} min", "Nouveautés : {0} min", "Cet objet est verrouillé.",
            "Mes annonces", "Cet objet ne peut pas être vendu au marché noir."),
        ["es"] = Rows(
            "Merets", "Más", "Elige un objeto", "Este", "Equipado",
            "Solo en el equipado", "Vista previa", "Mostrar en el chat", "Guía", "Acción principal",
            "Otra acción", "Ahora no es posible.", "Un momento, por favor.", "El precio ha cambiado. Compruébalo de nuevo.",
            "Precio", "Total", "Recibes", "Tienes", "OK",
            "Probar", "Receta", "Aquí no hay nada.", "No se encontró nada.", "Pronto habrá novedades",
            "Novedades: {0} d {1} h", "Novedades: {0} h {1} min", "Novedades: {0} min", "Este objeto está bloqueado.",
            "Mis anuncios", "Este objeto no se puede vender en el mercado negro."),
        ["cn"] = Rows(
            "梅瑞特", "更多", "请选择道具", "此道具", "已装备",
            "仅限已装备的道具", "预览", "发送到聊天", "指南", "主要操作",
            "其他操作", "现在无法进行。", "请稍候。", "价格已变更，请重新确认。",
            "价格", "合计", "获得", "持有", "确定",
            "试穿", "配方", "这里没有道具。", "没有搜索结果。", "新商品即将到货",
            "新商品：{0}天{1}小时后", "新商品：{0}小时{1}分钟后", "新商品：{0}分钟后", "此道具已锁定。",
            "我的商品", "此道具无法在黑市出售。"),
        ["jp"] = Rows(
            "メレット", "その他", "アイテムを選んでください", "このアイテム", "装備中",
            "装備中のものだけ", "プレビュー", "チャットに表示", "ガイド", "メイン操作",
            "その他の操作", "今はできません。", "少々お待ちください。", "価格が変わりました。もう一度確認してください。",
            "価格", "合計", "受け取る金額", "所持金", "OK",
            "試着", "レシピ", "何もありません。", "見つかりませんでした。", "まもなく新商品入荷",
            "新商品：{0}日{1}時間後", "新商品：{0}時間{1}分後", "新商品：{0}分後", "このアイテムはロックされています。",
            "出品中", "このアイテムはブラックマーケットに出品できません。"),
    };

    static Dictionary<string, string> Rows(params string[] words)
    {
        if (words.Length != Keys.Length) throw new ArgumentException("a language has another number of texts than there are keys");
        var rows = new Dictionary<string, string>();
        for (int i = 0; i < Keys.Length; i++) rows["$s_ms2godot_" + Keys[i]] = words[i];
        return rows;
    }
}
