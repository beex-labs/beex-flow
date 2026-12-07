using System.Text.RegularExpressions;
using BeeXFlow.Models;

namespace BeeXFlow.Services;

public record RegionInfo(string Code, string DisplayName)
{
    public bool IsKnown => !string.IsNullOrEmpty(Code);
}

public static class NodeRegionDetector
{
    private readonly record struct RegionPattern(string Code, string DisplayName, string[] Keywords, string[] CodeTokens);

    private static readonly RegionPattern[] Patterns =
    [
        new("HK", "香港", ["🇭🇰", "香港", "hong kong", "hongkong", "hkt", "hkbn", "hgc", "pccw", "cmi"], ["HK", "HKG"]),
        new("TW", "台湾", ["🇹🇼", "台湾", "台灣", "台北", "臺北", "新北", "高雄", "彰化", "taiwan", "taipei", "hinet"], ["TW", "TWN", "TPE"]),
        new("MO", "澳门", ["🇲🇴", "澳门", "澳門", "macau", "macao"], ["MO", "MAC"]),
        new("JP", "日本", ["🇯🇵", "日本", "东京", "東京", "大阪", "埼玉", "名古屋", "福冈", "福岡", "冲绳", "japan", "tokyo", "osaka", "saitama", "nagoya", "fukuoka", "kix", "nrt"], ["JP", "JPN"]),
        new("SG", "新加坡", ["🇸🇬", "新加坡", "狮城", "獅城", "星洲", "singapore"], ["SG", "SGP"]),
        new("KR", "韩国", ["🇰🇷", "韩国", "韓國", "首尔", "首爾", "春川", "釜山", "korea", "seoul", "busan"], ["KR", "KOR"]),
        new("US", "美国", ["🇺🇸", "美国", "美國", "洛杉矶", "洛杉磯", "圣何塞", "聖何塞", "硅谷", "矽谷", "西雅图", "西雅圖", "纽约", "紐約", "芝加哥", "达拉斯", "達拉斯", "迈阿密", "邁阿密", "凤凰城", "俄勒冈", "弗吉尼亚", "华盛顿", "旧金山", "三藩市", "america", "united states", "los angeles", "san jose", "silicon valley", "seattle", "new york", "chicago", "dallas", "miami", "phoenix", "oregon", "virginia", "washington", "ashburn", "fremont", "las vegas", "atlanta"], ["US", "USA", "LAX", "SJC", "SEA", "NYC", "ORD", "DFW"]),
        new("UK", "英国", ["🇬🇧", "英国", "英國", "伦敦", "倫敦", "曼彻斯特", "united kingdom", "britain", "england", "london", "manchester"], ["UK", "GB", "GBR", "LON"]),
        new("DE", "德国", ["🇩🇪", "德国", "德國", "法兰克福", "法蘭克福", "柏林", "慕尼黑", "germany", "frankfurt", "berlin", "munich"], ["DE", "DEU"]),
        new("FR", "法国", ["🇫🇷", "法国", "法國", "巴黎", "马赛", "france", "paris", "marseille"], ["FR", "FRA", "CDG"]),
        new("NL", "荷兰", ["🇳🇱", "荷兰", "荷蘭", "阿姆斯特丹", "netherlands", "holland", "amsterdam"], ["NL", "NLD", "AMS"]),
        new("CA", "加拿大", ["🇨🇦", "加拿大", "多伦多", "多倫多", "温哥华", "溫哥華", "蒙特利尔", "canada", "toronto", "vancouver", "montreal"], ["CA", "CAN"]),
        new("AU", "澳大利亚", ["🇦🇺", "澳大利亚", "澳大利亞", "澳洲", "悉尼", "墨尔本", "墨爾本", "australia", "sydney", "melbourne"], ["AU", "AUS", "SYD"]),
        new("IN", "印度", ["🇮🇳", "印度", "孟买", "孟買", "新德里", "班加罗尔", "india", "mumbai", "delhi", "bangalore", "chennai"], ["IN", "IND"]),
        new("RU", "俄罗斯", ["🇷🇺", "俄罗斯", "俄羅斯", "莫斯科", "圣彼得堡", "伯力", "海参崴", "russia", "moscow", "petersburg"], ["RU", "RUS"]),
        new("TR", "土耳其", ["🇹🇷", "土耳其", "伊斯坦布尔", "伊斯坦堡", "turkey", "turkiye", "istanbul"], ["TR", "TUR"]),
        new("MY", "马来西亚", ["🇲🇾", "马来西亚", "馬來西亞", "马来", "馬來", "吉隆坡", "malaysia", "kuala lumpur"], ["MY", "MYS"]),
        new("TH", "泰国", ["🇹🇭", "泰国", "泰國", "曼谷", "thailand", "bangkok"], ["TH", "THA"]),
        new("VN", "越南", ["🇻🇳", "越南", "胡志明", "河内", "河內", "vietnam", "hanoi", "ho chi minh"], ["VN", "VNM"]),
        new("PH", "菲律宾", ["🇵🇭", "菲律宾", "菲律賓", "马尼拉", "馬尼拉", "philippines", "manila"], ["PH", "PHL"]),
        new("ID", "印度尼西亚", ["🇮🇩", "印度尼西亚", "印度尼西亞", "印尼", "雅加达", "雅加達", "indonesia", "jakarta"], ["ID", "IDN"]),
        new("CH", "瑞士", ["🇨🇭", "瑞士", "苏黎世", "蘇黎世", "日内瓦", "switzerland", "zurich", "geneva"], ["CH", "CHE"]),
        new("IT", "意大利", ["🇮🇹", "意大利", "義大利", "米兰", "米蘭", "罗马", "italy", "milan", "rome"], ["IT", "ITA"]),
        new("ES", "西班牙", ["🇪🇸", "西班牙", "马德里", "馬德里", "巴塞罗那", "spain", "madrid", "barcelona"], ["ES", "ESP"]),
        new("PL", "波兰", ["🇵🇱", "波兰", "波蘭", "华沙", "華沙", "poland", "warsaw"], ["PL", "POL"]),
        new("SE", "瑞典", ["🇸🇪", "瑞典", "斯德哥尔摩", "sweden", "stockholm"], ["SE", "SWE"]),
        new("FI", "芬兰", ["🇫🇮", "芬兰", "芬蘭", "赫尔辛基", "finland", "helsinki"], ["FI", "FIN"]),
        new("IE", "爱尔兰", ["🇮🇪", "爱尔兰", "愛爾蘭", "都柏林", "ireland", "dublin"], ["IE", "IRL"]),
        new("BR", "巴西", ["🇧🇷", "巴西", "圣保罗", "聖保羅", "brazil", "sao paulo"], ["BR", "BRA"]),
        new("AR", "阿根廷", ["🇦🇷", "阿根廷", "布宜诺斯艾利斯", "argentina", "buenos aires"], ["AR", "ARG"]),
        new("AE", "阿联酋", ["🇦🇪", "阿联酋", "阿聯酋", "迪拜", "杜拜", "dubai", "uae", "emirates"], ["AE", "UAE"]),
        new("CN", "中国", ["🇨🇳", "中国", "中國", "回国", "回國", "北京", "上海", "广州", "廣州", "深圳", "杭州", "成都", "china"], ["CN", "CHN"])
    ];

    public static RegionInfo DetectRegion(ProxyNode? node)
    {
        if (node == null) return new RegionInfo("", "未识别地区");
        var text = (node.Name ?? "").Trim();
        if (string.IsNullOrEmpty(text)) return new RegionInfo("", "未识别地区");

        // 1. Flag emojis and explicit Chinese / English keywords
        foreach (var p in Patterns)
        {
            foreach (var kw in p.Keywords)
            {
                if (text.Contains(kw, StringComparison.OrdinalIgnoreCase))
                    return new RegionInfo(p.Code, p.DisplayName);
            }
        }

        // 2. Bounded ISO region code tokens (e.g. "JP-21033", "JP01", "[HK]", "US_LAX")
        foreach (var p in Patterns)
        {
            foreach (var tok in p.CodeTokens)
            {
                if (Regex.IsMatch(text, $@"(?<![A-Za-z]){Regex.Escape(tok)}(?![A-Za-z])", RegexOptions.IgnoreCase))
                    return new RegionInfo(p.Code, p.DisplayName);
            }
        }

        return new RegionInfo("", "未识别地区");
    }

    public static List<ProxyNode> GetSameRegionCandidates(ProxyNode current, IEnumerable<ProxyNode> allNodes)
    {
        var region = DetectRegion(current);
        if (!region.IsKnown) return new List<ProxyNode>();

        return allNodes
            .Where(n => !string.Equals(n.Id, current.Id, StringComparison.OrdinalIgnoreCase))
            .Where(n => string.Equals(DetectRegion(n).Code, region.Code, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }
}
