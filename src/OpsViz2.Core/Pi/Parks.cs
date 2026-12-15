namespace OpsViz2.Core.Pi;

/// <summary>Мнемосхемы резервуарных парков и шаблон тренда из макросов Excel (ProcessBook PDI).</summary>
public sealed record ParkScheme(string Name, string PdiPath);

public static class Parks
{
    private const string Root = @"\\piweb\PIAV\catalog\Neftepererabativayushii z-d\Ceha";

    public static IReadOnlyList<ParkScheme> All { get; } = new[]
    {
        new ParkScheme("Парк АВТ", Root + @"\Ceh 3\Park AVT\Universalnii rezervuar parka AVT.pdi"),
        new ParkScheme("Парк ГО-2", Root + @"\Ceh 9\tovarnii park GO-2\universalnii rezervuar parka GO-2.pdi"),
        new ParkScheme("Парк Л-16-1", Root + @"\Ceh 9\tovarnii park L-16\Universalnii rezervuar parka L-16-1.pdi"),
        new ParkScheme("Парк 10 32", Root + @"\Ceh 9\Park\Universalnii rezervuar parka 10 32.pdi"),
        new ParkScheme("Парк Л-35-11", Root + @"\Ceh 10\park L-35-11\Universalnii rezervuar parka 35-11-1.pdi"),
        new ParkScheme("Парк Л-35-6", Root + @"\Ceh 11\tovarnii park L-35-6\Universalnii rezervuar parka 35_6.pdi"),
        new ParkScheme("Парк УПБ", Root + @"\Ceh 11\Park UPB\Universalnii rezervuar parka UPB.pdi"),
        new ParkScheme("Парк СГК", Root + @"\Ceh 18\Park UPB\Universalnii rezervuar parka SGK.pdi"),
        new ParkScheme("Парк АСН", Root + @"\Ceh\TSC\ASN\Universalnii rezervuar parka ASN.pdi"),
        new ParkScheme("Парк ЭЛОУ", Root + @"\Ceh\TSC\Park ELOU\Universalnii rezervuar Park ELOU.pdi"),
        new ParkScheme("Парк пл. Б", Root + @"\Ceh\TSC\ploshadka B\Universalnii rezervuar B.pdi"),
        new ParkScheme("Парк пл. В", Root + @"\Ceh\TSC\ploshadka V\Universalnii rezervuar V.pdi"),
        new ParkScheme("Парк пл. Г", Root + @"\Ceh\TSC\ploshadka G\Universalnii rezervuar G.pdi"),
        new ParkScheme("Парк пл. Д", Root + @"\Ceh\TSC\ploshadka D\Universalnii rezervuar D.pdi")
    };

    /// <summary>Шаблон «Универсальный тренд» (лист «Тренд» старой книги).</summary>
    public const string TrendTemplatePdi = @"\\piweb\PIAV\catalog\Universalnii_trend.pdi";
}
