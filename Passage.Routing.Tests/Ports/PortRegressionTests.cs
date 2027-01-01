using Microsoft.VisualBasic.FileIO;
using Passage.Routing.Approaches;
using Passage.Routing.Coastal;
using Passage.Routing.Contracts;
using Passage.Routing.Network;
using Passage.Routing.Geography;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Passage.Routing.Tests;

// Exercise the production route service with named ports in both directions.
[Xunit.Trait("Category", "Ports")]
public sealed class PortRegressionTests(
    PortRoutingFixture fixture,
    ITestOutputHelper output
) : IClassFixture<PortRoutingFixture>
{
    private static readonly Lazy<Dictionary<string, string[]>> Controls = new(
        () => File.ReadLines(Path.Combine(AppContext.BaseDirectory, "port-controls.csv"))
            .Skip(1)
            .Select(line => line.Split(','))
            .ToDictionary(fields => fields[0])
    );

    public static IEnumerable<object[]> Directions()
    {
        var controls = new Dictionary<string, string[]>(Controls.Value);
        using var list = new TextFieldParser(Path.Combine(AppContext.BaseDirectory, "regression list.csv"));
        list.SetDelimiters(",");
        list.ReadFields();
        var codes = new HashSet<string>();
        var pairs = new HashSet<(string, string, GeoPoint, GeoPoint)>();
        while (!list.EndOfData)
        {
            var code = list.ReadFields()![0];
            Assert.True(codes.Add(code), $"Duplicate port {code}");
            if (code == "DEKIE")
            {
                continue;
            }
            Assert.True(controls.Remove(code, out _), $"Missing control for {code}");
            var row = Controls.Value[code];
            var primary = Point(row[1], row[2]);
            var partner = Point(row[4], row[5]);
            if (pairs.Contains((row[3], code, partner, primary)))
            {
                continue; // Both directions use identical stops and all checks examine the ordered route.
            }
            pairs.Add((code, row[3], primary, partner));
            yield return [code, "Inbound"];
            yield return [code, "Outbound"];
        }
        Assert.Empty(controls);

    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("EESMA", "EERMS", 58.5369, 22.2386)]
    [InlineData("EESMA", "SEVBY", 58.5369, 22.2386)]
    [InlineData("MUPLU", "MUPMA", -20.1405, 57.487)]
    [InlineData("MUPLU", "SCPOV", -20.1405, 57.487)]
    [InlineData("MUPLU", "RERUN", -20.1405, 57.487)]
    [InlineData("ITATX", "ITCAG", 39.9389, 9.7029)]
    [InlineData("ITATX", "ITQOS", 39.9389, 9.7029)]
    [InlineData("TRGUL", "TRBXN", 37.2546, 27.603)]
    [InlineData("TRGUL", "GRKGS", 37.2546, 27.603)]
    [InlineData("DZORN", "ESCRS", 35.7147, -0.625)]
    [InlineData("DZORN", "DZAZW", 35.7147, -0.625)]
    [InlineData("KHKOS", "VNPQC", 10.644, 103.499)]
    [InlineData("KHKOS", "THTTE", 10.644, 103.499)]
    [InlineData("JMROP", "JMPKS", 17.8235, -77.139)]
    [InlineData("JMROP", "JMPEV", 17.8235, -77.139)]
    [InlineData("DOSPM", "DOLRM", 18.441, -69.315)]
    [InlineData("DOSPM", "DOBCC", 18.441, -69.315)]
    [InlineData("ERMSW", "YERAI", 15.6159, 39.4748)]
    [InlineData("ERMSW", "YEBLH", 15.6159, 39.4748)]
    [InlineData("OMDQM", "OMQAL", 19.6825, 57.723)]
    [InlineData("OMDQM", "OMSLL", 19.6825, 57.723)]
    [InlineData("YEASR", "YEZAM", 14.691, 49.489)]
    [InlineData("YEASR", "YEBLH", 14.691, 49.489)]
    [InlineData("HNSLO", "SVLUN", 13.402, -87.423)]
    [InlineData("HNSLO", "NICIO", 13.402, -87.423)]
    [InlineData("TNSFA", "TNASH", 34.72569030282905, 10.778275842180967)]
    [InlineData("TNSFA", "TNBIZ", 34.72569030282905, 10.778275842180967)]
    [InlineData("EGRSU", "EGSUZ", 29.581, 32.697)]
    [InlineData("EGRSU", "EGSOK", 29.581, 32.697)]
    [InlineData("LYABK", "TNDID", 33.1116, 11.673)]
    [InlineData("LYABK", "TNZRZ", 33.1116, 11.673)]
    [InlineData("MGMOQ", "MGMXT", -20.305, 44.256)]
    [InlineData("MGMOQ", "MGTLE", -20.305, 44.256)]
    [InlineData("FMPNI", "MHENT", 6.985, 158.1955)]
    [InlineData("FMPNI", "MHKWA", 6.985, 158.1955)]
    [InlineData("PRGUX", "PRPSE", 17.949, -66.9075)]
    [InlineData("PRGUX", "PRGUY", 17.949, -66.9075)]
    [InlineData("EGAIS", "EGRSU", 29.6464, 32.3765)]
    [InlineData("EGAIS", "EGSUZ", 29.6464, 32.3765)]
    [InlineData("TNTUN", "TNSFA", 36.8064, 10.302)]
    [InlineData("TNTUN", "TNBIZ", 36.8064, 10.302)]
    [InlineData("BHAMH", "BHMIN", 26.246, 50.572)]
    [InlineData("BHAMH", "BHKBS", 26.246, 50.572)]
    [InlineData("BHAMH", "SADMM", 26.246, 50.572)]
    [InlineData("AUPWL", "AUDAM", -20.574, 117.188)]
    [InlineData("AUPWL", "AUPHE", -20.574, 117.188)]
    [InlineData("GMBJL", "GWOXB", 13.4463, -16.569)]
    [InlineData("GMBJL", "SNDKR", 13.4463, -16.569)]
    [InlineData("GAOWE", "GAPOG", 0.294, 9.492)]
    [InlineData("GAOWE", "GALBV", 0.294, 9.492)]
    [InlineData("GALBV", "GAPOG", 0.402, 9.426)]
    [InlineData("GALBV", "GAOWE", 0.402, 9.426)]
    [InlineData("NCBUG", "NCKOU", -21.145, 165.555)]
    [InlineData("NCBUG", "NCNOU", -21.145, 165.555)]
    [InlineData("NCBUG", "VUVLI", -21.145, 165.555)]
    [InlineData("NCKOU", "NCBUG", -21.3766, 165.8278)]
    [InlineData("NCKOU", "NCNOU", -21.3766, 165.8278)]
    [InlineData("NCKOU", "VUVLI", -21.3766, 165.8278)]
    [InlineData("FOSRV", "FORVK", 62.0716, -7.3265)]
    [InlineData("FOSRV", "FOVES", 62.0716, -7.3265)]
    [InlineData("GLJFR", "GLJGR", 61.99472704038469, -49.67427055498322)]
    [InlineData("GLJFR", "GLFHN", 61.99472704038469, -49.67427055498322)]
    [InlineData("GFDDC", "SRICK", 4.851, -52.274)]
    [InlineData("GFDDC", "BRBEL", 4.851, -52.274)]
    [InlineData("TNSFA", "TNTUN", 34.72569030282905, 10.778275842180967)]
    [InlineData("COTCO", "COBUN", 1.8179, -78.7306)]
    [InlineData("COTCO", "ECESM", 1.8179, -78.7306)]
    [InlineData("PKBQM", "PKKHI", 24.771, 67.339)]
    [InlineData("PKBQM", "INMDV", 24.771, 67.339)]
    [InlineData("BNBWN", "BNMUA", 4.8853, 114.9438)]
    [InlineData("BNBWN", "BNLUM", 4.8853, 114.9438)]
    [InlineData("BNBWN", "MYBKI", 4.8853, 114.9438)]
    [InlineData("BNBWN", "SGKEP", 4.8853, 114.9438)]
    [InlineData("BNMUA", "BNBWN", 5.0247, 115.0735)]
    [InlineData("BNMUA", "MYBKI", 5.0247, 115.0735)]
    [InlineData("CMDLA", "CMLIT", 4.039, 9.674)]
    [InlineData("CMDLA", "GQPET", 4.039, 9.674)]
    [InlineData("GWCAC", "SNRQ2", 12.27975, -16.16555)]
    [InlineData("GWCAC", "GWOXB", 12.27975, -16.16555)]
    [InlineData("GYLDN", "GYGEO", 6.0005, -58.3061)]
    [InlineData("GYLDN", "GYNAM", 6.0005, -58.3061)]
    [InlineData("SNLYN", "GMBJL", 14.165953, -16.164374)]
    [InlineData("SNLYN", "SNDKR", 14.165953, -16.164374)]
    [InlineData("SNLYN", "SNMBA", 14.165953, -16.164374)]
    [InlineData("PLSZZ", "SEAHU", 53.425, 14.5652)]
    [InlineData("PLSZZ", "PLPLC", 53.425, 14.5652)]
    [InlineData("PLPLC", "PLSWI", 53.5666, 14.589)]
    [InlineData("PAPED", "PACHA", 8.3731, -82.4345)]
    [InlineData("PAPED", "PAAML", 8.3731, -82.4345)]
    [InlineData("VNTHO", "VNPHU", 19.79335, 105.8224)]
    [InlineData("VNTHO", "VNCLI", 19.79335, 105.8224)]
    [InlineData("VNTHO", "VNHPH", 19.79335, 105.8224)]
    [InlineData("PYASU", "BRTRM", -25.272, -57.6503)]
    [InlineData("PYASU", "ARBUE", -25.272, -57.6503)]
    [InlineData("PYASU", "ARROS", -25.272, -57.6503)]
    [InlineData("PEIQT", "ECPBO", -3.727, -73.238)]
    [InlineData("PEIQT", "ECGYE", -3.727, -73.238)]
    [InlineData("PEIQT", "BRMAO", -3.727, -73.238)]
    [InlineData("SRMOJ", "GFDDC", 5.6334, -54.41649)]
    [InlineData("SRMOJ", "SRICK", 5.6334, -54.41649)]
    [InlineData("SRPBM", "GYGEO", 5.808, -55.1646)]
    [InlineData("SRPBM", "SRICK", 5.808, -55.1646)]
    [InlineData("SRPRM", "SRPBM", 5.616, -55.09)]
    [InlineData("SRPRM", "SRMOJ", 5.616, -55.09)]
    [InlineData("UYPDU", "UYFZB", -32.3157, -58.1047)]
    [InlineData("UYPDU", "ARBUE", -32.3157, -58.1047)]
    [InlineData("UYFZB", "UYPDU", -33.1101, -58.315)]
    [InlineData("UYFZB", "ARBUE", -33.1101, -58.315)]
    [InlineData("ARCOC", "ARCOL", -31.4054, -58.0023)]
    [InlineData("ARCOC", "PYASU", -31.4054, -58.0023)]
    [InlineData("ARCOC", "ARBUE", -31.4054, -58.0023)]
    [InlineData("ARCOL", "ARCOC", -32.2197, -58.1309)]
    [InlineData("ARCOL", "ARCOU", -32.2197, -58.1309)]
    [InlineData("ARCOU", "UYPDU", -32.48765, -58.22125)]
    [InlineData("ARCOU", "ARBUE", -32.48765, -58.22125)]
    [InlineData("ARDME", "ARPRA", -32.0627, -60.65193)]
    [InlineData("ARDME", "ARROS", -32.0627, -60.65193)]
    [InlineData("ARPRA", "ARDME", -31.7177, -60.523)]
    [InlineData("ARPRA", "ARBUE", -31.7177, -60.523)]
    [InlineData("ARSFN", "ARPRA", -31.655, -60.698)]
    [InlineData("ARSFN", "ARROS", -31.655, -60.698)]
    [InlineData("ARSLO", "ARROS", -32.7510259, -60.72312612510075)]
    [InlineData("ARSLO", "ARSMA", -32.7510259, -60.72312612510075)]
    [InlineData("ARSNS", "ARROS", -33.324, -60.2165)]
    [InlineData("ARSNS", "ARBUE", -33.324, -60.2165)]
    [InlineData("ARROS", "PYASU", -33.0583406, -60.5696597)]
    [InlineData("ARROS", "ARBUE", -33.0583406, -60.5696597)]
    [InlineData("ARSMA", "ARROS", -32.6579096, -60.7336573)]
    [InlineData("ARSMA", "ARBUE", -32.6579096, -60.7336573)]
    [InlineData("CDMAT", "CDBNW", -5.8169, 13.4496)]
    [InlineData("CDMAT", "CGPNR", -5.8169, 13.4496)]
    [InlineData("CDBOA", "CDBNW", -5.8603, 13.0518)]
    [InlineData("CDBOA", "CDMAT", -5.8603, 13.0518)]
    [InlineData("CDBOA", "AOCAB", -5.8603, 13.0518)]
    [InlineData("CDBNW", "CDBOA", -6.046, 12.393)]
    [InlineData("CDBNW", "CGPNR", -6.046, 12.393)]
    [InlineData("HRPLE", "BANEM", 43.0457, 17.424)]
    [InlineData("HRPLE", "HRSPU", 43.0457, 17.424)]
    [InlineData("HRRAS", "HROMI", 45.0253, 14.0522)]
    [InlineData("HRRAS", "HRPUY", 45.0253, 14.0522)]
    [InlineData("TWHUN", "TWSUO", 23.9814, 121.6302)]
    [InlineData("TWHUN", "TWTXG", 23.9814, 121.6302)]
    [InlineData("TWSUO", "TWKEL", 24.5983, 121.8656)]
    [InlineData("PGROR", "PGLAE", -8.8956, 148.4945)]
    [InlineData("PGROR", "PGRAB", -8.8956, 148.4945)]
    [InlineData("PGROR", "PGVAI", -8.8956, 148.4945)]
    [InlineData("PGVAI", "PGWWK", -2.6832, 141.2784)]
    [InlineData("PGVAI", "PGMAG", -2.6832, 141.2784)]
    [InlineData("ISSAU", "ISISA", 65.7552, -19.646)]
    [InlineData("ISSAU", "ISSKA", 65.7552, -19.646)]
    [InlineData("ISSIG", "ISDAL", 66.1486, -18.902)]
    [InlineData("ISSIG", "ISOLF", 66.1486, -18.902)]
    [InlineData("ISTHO", "ISRAU", 66.1955, -15.336)]
    [InlineData("ISTHO", "ISVPN", 66.1955, -15.336)]
    [InlineData("GCCOG", "GALBV", 1.07996, 9.6852)]
    [InlineData("GQSSG", "CMKBI", 3.7609, 8.7798)]
    [InlineData("GQSSG", "GQPET", 3.7609, 8.7798)]
    [InlineData("NIBEF", "NIPUZ", 12.012972727114057, -83.75758898792031)]
    [InlineData("NIBEF", "COADZ", 12.012972727114057, -83.75758898792031)]
    [InlineData("NIELB", "COADZ", 11.989482860226534, -83.6958763304414)]
    [InlineData("GRMEL", "GRITA", 38.3601, 21.4189)]
    [InlineData("GRMEL", "GRAST", 38.3601, 21.4189)]
    [InlineData("GRTSI", "GRACL", 39.1621, 22.8515)]
    [InlineData("GRTSI", "GRVOL", 39.1621, 22.8515)]
    [InlineData("PHBXU", "PHNAS", 8.9516, 125.5441)]
    [InlineData("PHBXU", "PHMAS", 8.9516, 125.5441)]
    [InlineData("PHILO", "PHCSI", 10.69164, 122.58448)]
    [InlineData("PHILO", "PHPUL", 10.69164, 122.58448)]
    [InlineData("THBSP", "THLCH", 11.2034, 99.5802)]
    [InlineData("THBSP", "THSGK", 11.2034, 99.5802)]
    [InlineData("THKAN", "MYLGK", 7.4102, 99.50735)]
    [InlineData("THKAN", "THKRV", 7.4102, 99.50735)]
    [InlineData("AEDXB", "AEAJM", 25.2738, 55.2795)]
    [InlineData("AEDXB", "AESHJ", 25.2738, 55.2795)]
    [InlineData("AEDXB", "AEHAM", 25.2738, 55.2795)]
    [InlineData("AEULR", "QAHAL", 24.4475, 54.5009)]
    [InlineData("AEULR", "AEAUH", 24.4475, 54.5009)]
    [InlineData("AEULR", "AEMBS", 24.4475, 54.5009)]
    [InlineData("AEHAM", "AEDXB", 25.4721, 55.4779)]
    [InlineData("IQBSR", "IQUQR", 30.5162, 47.8472)]
    [InlineData("IQBSR", "IRBKM", 30.5162, 47.8472)]
    [InlineData("IQBSR", "IQMAB", 30.5162, 47.8472)]
    [InlineData("IQUQR", "IQKAZ", 30.056696, 47.9355801)]
    [InlineData("IQUQR", "IQMAB", 30.056696, 47.9355801)]
    [InlineData("IQKAZ", "IQMAB", 30.124, 47.91)]
    [InlineData("IRABD", "IQKAZ", 30.3256, 48.285)]
    [InlineData("IRABD", "IRKHO", 30.3256, 48.285)]
    [InlineData("IRABD", "IQMAB", 30.3256, 48.285)]
    [InlineData("IRKHO", "IQBSR", 30.4399, 48.1428)]
    [InlineData("IRKHO", "IQKAZ", 30.4399, 48.1428)]
    [InlineData("ECPBO", "ECPEV", -3.2623, -80.0034)]
    [InlineData("ECPBO", "PEIQT", -3.2623, -80.0034)]
    [InlineData("ECPEV", "ECPBO", -2.286958153571646, -79.90443251316482)]
    [InlineData("ECPEV", "ECGYE", -2.286958153571646, -79.90443251316482)]
    [InlineData("KPNAM", "CNDDZ", 38.7172, 125.395)]
    [InlineData("KPNAM", "KPHAE", 38.7172, 125.395)]
    [InlineData("KPNAM", "KPSGN", 38.7172, 125.395)]
    [InlineData("KPSGN", "KPHAE", 38.7371, 125.61655)]
    [InlineData("KPSGN", "KPNAM", 38.7371, 125.61655)]
    [InlineData("MMBSX", "INIXZ", 16.77816, 94.729)]
    [InlineData("MMBSX", "MMRGN", 16.77816, 94.729)]
    [InlineData("MMRGN", "MMBSX", 16.7668, 96.1558)]
    [InlineData("MMRGN", "MMAKY", 16.7668, 96.1558)]
    [InlineData("MMMER", "THBSP", 12.4356, 98.5928)]
    [InlineData("PTAVE", "PTDOU", 40.6523, -8.7168)]
    [InlineData("PTAVE", "ESVGO", 40.6523, -8.7168)]
    [InlineData("PTFDF", "PTLEI", 40.1455, -8.8515)]
    [InlineData("PTFDF", "PTDOU", 40.1455, -8.8515)]
    [InlineData("PTVDC", "ESMPG", 41.6852, -8.832)]
    [InlineData("PTVDC", "PTLEI", 41.6852, -8.832)]
    [InlineData("MZBEW", "MZINE", -19.82, 34.833)]
    [InlineData("MZBEW", "MZINH", -19.82, 34.833)]
    [InlineData("MZPBE", "MZUEL", -17.72216, 37.187)]
    [InlineData("MZPBE", "MZPEB", -17.72216, 37.187)]
    [InlineData("MZUEL", "MZPBE", -17.8869, 36.892)]
    [InlineData("MZUEL", "MZINE", -17.8869, 36.892)]
    [InlineData("MZPEB", "MZPBE", -17.2729, 38.1286)]
    [InlineData("CUBAN", "CUFEL", 20.9183, -75.7054)]
    [InlineData("CUBAN", "CUANT", 20.9183, -75.7054)]
    [InlineData("CUCFG", "CUPAL", 22.1401, -80.4576)]
    [InlineData("CUCFG", "CUCAS", 22.1401, -80.4576)]
    [InlineData("CUGUB", "CUSCU", 19.992148485854745, -75.14824970315219)]
    [InlineData("CUGUB", "CUBCA", 19.992148485854745, -75.14824970315219)]
    [InlineData("CUICR", "CUANT", 20.7154, -75.5487)]
    [InlineData("CUICR", "CUFEL", 20.7154, -75.5487)]
    [InlineData("CUBCA", "CUGUB", 20.3521, -74.506)]
    [InlineData("BEBGS", "BEOST", 51.235, 3.2209)]
    [InlineData("BEBGS", "BENIE", 51.235, 3.2209)]
    [InlineData("BEBGS", "NLTNZ", 51.235, 3.2209)]
    [InlineData("BEBGS", "NLHAN", 51.235, 3.2209)]
    [InlineData("BEBRU", "NLTNZ", 50.8675205, 4.3548461)]
    [InlineData("BEBRU", "NLHAN", 50.8675205, 4.3548461)]
    [InlineData("BEBRU", "BEGNE", 50.8675205, 4.3548461)]
    [InlineData("BEZEE", "NLVLI", 51.352, 3.194)]
    [InlineData("BEZEE", "BEOST", 51.352, 3.194)]
    [InlineData("BEZEE", "BENIE", 51.352, 3.194)]
    [InlineData("BEZEE", "NLTNZ", 51.352, 3.194)]
    [InlineData("CLPMC", "CLCRR", -41.4851, -72.9573)]
    [InlineData("CLPNT", "CLPUQ", -51.7305, -72.5166)]
    [InlineData("CLWCA", "CLPCH", -42.4815, -73.75615)]
    [InlineData("CLWCA", "CLQMC", -42.4815, -73.75615)]
    [InlineData("CLZAL", "CLQMC", -39.82452, -73.2523)]
    [InlineData("CLZAL", "CLCRR", -39.82452, -73.2523)]
    [InlineData("IEKLR", "IEFEN", 52.62660524015102, -9.500371204307083)]
    [InlineData("IEKLR", "IETAR", 52.62660524015102, -9.500371204307083)]
    [InlineData("IELMK", "IECOB", 52.65865, -8.647)]
    [InlineData("IELMK", "IEFOV", 52.65865, -8.647)]
    [InlineData("IENRS", "IEMTL", 52.394, -6.949)]
    [InlineData("IENRS", "IEROE", 52.394, -6.949)]
    [InlineData("IESLI", "IEKBS", 54.28131, -8.489)]
    [InlineData("IEWAT", "IEORK", 52.2623, -7.109)]
    [InlineData("IEWAT", "IEROE", 52.2623, -7.109)]
    [InlineData("VECAR", "VECUP", 10.1366, -63.0434)]
    [InlineData("VECAR", "VEPHO", 10.1366, -63.0434)]
    [InlineData("VECBL", "VEPZO", 8.14649, -63.55294)]
    [InlineData("VECBL", "VEPRG", 8.14649, -63.55294)]
    [InlineData("VEPLA", "VEGUI", 8.36315, -62.6889)]
    [InlineData("VEPLA", "TTPTF", 8.36315, -62.6889)]
    [InlineData("VEPZO", "VECBL", 8.3417, -62.717)]
    [InlineData("VEPZO", "TTPTF", 8.3417, -62.717)]
    [InlineData("ESGIJ", "ESAVS", 43.5635, -5.6877)]
    [InlineData("ESHUV", "PTVNC", 37.2426219395919, -6.9574137830982234)]
    [InlineData("ESHUV", "ESROT", 37.2426219395919, -6.9574137830982234)]
    [InlineData("ESLPA", "ESSCT", 28.135, -15.4111)]
    [InlineData("ESMAH", "ESIBZ", 39.8909, 4.2685)]
    [InlineData("ESMAH", "ESALD", 39.8909, 4.2685)]
    [InlineData("ESSFU", "FRPOV", 41.775300730595276, 3.033802905678904)]
    [InlineData("ESSFU", "ESPAL", 41.775300730595276, 3.033802905678904)]
    [InlineData("ESSVQ", "MAPTM", 37.356, -5.99378)]
    [InlineData("ESSVQ", "ESROT", 37.356, -5.99378)]
    [InlineData("MXFRN", "MXCME", 18.5362, -92.6555)]
    [InlineData("MXFRN", "MXDBT", 18.5362, -92.6555)]
    [InlineData("MXMTT", "MXCOA", 17.9774, -94.546)]
    [InlineData("MXMTT", "MXSCX", 17.9774, -94.546)]
    [InlineData("MXMZT", "MXPVR", 23.194, -106.4138)]
    [InlineData("MXTAM", "MXATM", 22.2122, -97.866)]
    [InlineData("MXTPB", "MXPIC", 25.59145284, -109.05687003965544)]
    [InlineData("MXTUX", "MXVER", 20.94787, -97.396)]
    [InlineData("MXTUX", "MXATM", 20.94787, -97.396)]
    [InlineData("INAZK", "INCCJ", 11.9465, 75.3113)]
    [InlineData("INAZK", "INBEY", 11.9465, 75.3113)]
    [InlineData("INBHU", "INDAH", 21.7591, 72.24875)]
    [InlineData("INBHU", "INHZA", 21.7591, 72.24875)]
    [InlineData("INCCU", "INHAL", 22.5476, 88.3038)]
    [InlineData("INCCU", "BDMGL", 22.5476, 88.3038)]
    [InlineData("INDAH", "INBHU", 21.7001, 72.5074)]
    [InlineData("INDAH", "INHZA", 21.7001, 72.5074)]
    [InlineData("INMDA", "INNSA", 21.1421, 72.7383)]
    [InlineData("INMDA", "INHZA", 21.1421, 72.7383)]
    [InlineData("INNAV", "INIXY", 22.9582, 70.4445)]
    [InlineData("INHZA", "INBHU", 21.0839, 72.6267)]
    [InlineData("INHZA", "INDAH", 21.0839, 72.6267)]
    [InlineData("INHZA", "INMDA", 21.0839, 72.6267)]
    [InlineData("ROBAB", "ROMID", 44.1766, 28.3961)]
    [InlineData("ROBRA", "UAIZM", 45.2681, 27.9811)]
    [InlineData("ROMED", "ROMAG", 44.24962, 28.3074)]
    [InlineData("ROMED", "ROCND", 44.24962, 28.3074)]
    [InlineData("ROMID", "ROCND", 44.32985, 28.671)]
    [InlineData("ROTCE", "UARNI", 45.1817, 28.795)]
    [InlineData("JPAMA", "JPHAN", 34.663, 135.3808)]
    [InlineData("JPAMA", "JPOSA", 34.663, 135.3808)]
    [InlineData("JPCHO", "JPKSM", 35.74418, 140.857493)]
    [InlineData("JPCHO", "JPCHB", 35.74418, 140.857493)]
    [InlineData("JPFKJ", "JPTRG", 36.19577495397974, 136.121001050081)]
    [InlineData("JPFKJ", "JPKNZ", 36.19577495397974, 136.121001050081)]
    [InlineData("JPNAO", "JPHMK", 37.19327, 138.25365)]
    [InlineData("JPNAO", "JPKWZ", 37.19327, 138.25365)]
    [InlineData("JPONX", "JPTKM", 34.3814, 133.1155)]
    [InlineData("JPONX", "JPHAB", 34.3814, 133.1155)]
    [InlineData("JPSBK", "JPMIY", 34.55925, 135.4076)]
    [InlineData("JPSBK", "JPOSA", 34.55925, 135.4076)]
    [InlineData("JPWKJ", "JPRMI", 45.41521, 141.687)]
    [InlineData("JPWKJ", "JPISI", 45.41521, 141.687)]
    [InlineData("BRAJU", "BRMCZ", -10.916, -37.0468)]
    [InlineData("BRAJU", "BRARB", -10.916, -37.0468)]
    [InlineData("BRAJU", "BRMDD", -10.916, -37.0468)]
    [InlineData("BRAJU", "BRSSA", -10.916, -37.0468)]
    [InlineData("BRCMA", "BRSTN", -2.2504, -49.4965)]
    [InlineData("BRCMA", "BRBEL", -2.2504, -49.4965)]
    [InlineData("BRCMA", "BRTUT", -2.2504, -49.4965)]
    [InlineData("BRCMA", "BRVDC", -2.2504, -49.4965)]
    [InlineData("BRIQI", "BRTUT", -2.5650681, -44.3809859)]
    [InlineData("BRLGA", "BRIBB", -28.5005, -48.782)]
    [InlineData("BRLGA", "BRITJ", -28.5005, -48.782)]
    [InlineData("BRLGA", "BRSFS", -28.5005, -48.782)]
    [InlineData("BRLGA", "BRTRM", -28.5005, -48.782)]
    [InlineData("BRPET", "UYLAP", -31.7844, -52.3334)]
    [InlineData("BRPET", "UYJIT", -31.7844, -52.3334)]
    [InlineData("BRPET", "UYMVD", -31.7844, -52.3334)]
    [InlineData("BRPET", "BRTRM", -31.7844, -52.3334)]
    [InlineData("BRPET", "BRRIG", -31.7844, -52.3334)]
    [InlineData("BRPOA", "BRTRM", -30.0278, -51.2348)]
    [InlineData("BRPOA", "BRIBB", -30.0278, -51.2348)]
    [InlineData("BRPOA", "BRITJ", -30.0278, -51.2348)]
    [InlineData("BRPOA", "BRSFS", -30.0278, -51.2348)]
    [InlineData("BRSTN", "BRCMA", -0.0592, -51.177)]
    [InlineData("BRSTN", "BRBEL", -0.0592, -51.177)]
    [InlineData("BRSTN", "BRSTM", -0.0592, -51.177)]
    [InlineData("CNHME", "CNWZO", 28.68815, 121.444)]
    [InlineData("CNHNK", "CNYZH", 30.5901, 114.3035)]
    [InlineData("CNNJI", "CNHNK", 32.1092, 118.734)]
    [InlineData("CNNJI", "CNYZH", 32.1092, 118.734)]
    [InlineData("CNWZO", "CNHME", 28.02976, 120.658)]
    [InlineData("CNWZO", "CNFZG", 28.02976, 120.658)]
    [InlineData("CNYIK", "CNBYQ", 40.68148, 122.218)]
    [InlineData("CNZHE", "CNYZH", 32.2006422, 119.6362458)]
    [InlineData("NLDOR", "NLSCE", 51.8055, 4.603)]
    [InlineData("NLHAR", "NLDHR", 53.17520524015102, 5.4088113243742)]
    [InlineData("NLHVH", "NLIJM", 51.9685, 4.133)]
    [InlineData("NLHVH", "NLEUR", 51.9685, 4.133)]
    [InlineData("NLMSL", "NLSCE", 51.9148, 4.244)]
    [InlineData("NLMSL", "NLTNZ", 51.9148, 4.244)]
    [InlineData("NLTNZ", "BEBGS", 51.3449009009009, 3.8145)]
    [InlineData("NLTNZ", "BEBRU", 51.3449009009009, 3.8145)]
    [InlineData("NLTNZ", "BEZEE", 51.3449009009009, 3.8145)]
    [InlineData("NLTNZ", "NLMSL", 51.3449009009009, 3.8145)]
    [InlineData("NLVLA", "NLDOR", 51.8979, 4.344)]
    [InlineData("NLVLA", "NLEUR", 51.8979, 4.344)]
    [InlineData("NLZAA", "NLEEM", 52.41865, 4.834)]
    [InlineData("MYBTN", "MYSBW", 2.16795, 111.6305)]
    [InlineData("MYBTN", "MYMYY", 2.16795, 111.6305)]
    [InlineData("MYKCH", "IDPNK", 1.629, 110.462)]
    [InlineData("MYKCH", "MYBTU", 1.629, 110.462)]
    [InlineData("MYLGK", "THKAN", 6.43195, 99.76245)]
    [InlineData("MYLGK", "THSGK", 6.43195, 99.76245)]
    [InlineData("MYMUA", "MYMEA", 2.04765, 102.56435)]
    [InlineData("MYSAR", "MYBTU", 2.1356, 111.5218)]
    [InlineData("MYSAR", "MYTMP", 2.1356, 111.5218)]
    [InlineData("MYSBW", "MYBTN", 2.2915, 111.8185)]
    [InlineData("MYSBW", "MYBTU", 2.2915, 111.8185)]
    [InlineData("MYTAN", "MYLUM", 4.0116, 101.0134)]
    [InlineData("MYTGG", "MYKEM", 5.3448, 103.1354)]
    [InlineData("MYTMP", "MYSAR", 2.156, 111.3447)]
    [InlineData("MYTMP", "MYBTU", 2.156, 111.3447)]
    [InlineData("DEBRE", "DEELS", 53.1067, 8.759)]
    [InlineData("DEBRE", "DEBKE", 53.1067, 8.759)]
    [InlineData("DEECK", "DEKAP", 54.474610586666664, 9.84431389)]
    [InlineData("DEECK", "DEREN", 54.474610586666664, 9.84431389)]
    [InlineData("DEHHF", "DENGL", 54.37362, 10.985)]
    [InlineData("DEHHF", "DEORT", 54.37362, 10.985)]
    [InlineData("DEITZ", "DEBRB", 53.91696, 9.514)]
    [InlineData("DEITZ", "DEGLU", 53.91696, 9.514)]
    [InlineData("DEKAP", "DEECK", 54.661, 9.93498)]
    [InlineData("DEKAP", "DKAUB", 54.661, 9.93498)]
    [InlineData("DELBC", "DEWIS", 53.8815, 10.69)]
    [InlineData("DELBC", "DETRV", 53.8815, 10.69)]
    [InlineData("DELEE", "DEEME", 53.21355, 7.443)]
    [InlineData("DENEH", "DEGLU", 53.80579, 9.0331)]
    [InlineData("DENEH", "DEBRB", 53.80579, 9.0331)]
    [InlineData("DEPAP", "NLDZL", 53.113, 7.3717)]
    [InlineData("DEPAP", "DEEME", 53.113, 7.3717)]
    [InlineData("DERSK", "DESTL", 54.09348, 12.129)]
    [InlineData("DERSK", "DKNTD", 54.09348, 12.129)]
    [InlineData("FRAMS", "FRPAP", 45.03761, -0.55989)]
    [InlineData("FRAMS", "FRLVE", 45.03761, -0.55989)]
    [InlineData("FRBAY", "ESPAS", 43.51, -1.49186)]
    [InlineData("FRBOD", "FRBYE", 44.8568, -0.55931)]
    [InlineData("FRBOD", "FRLVE", 44.8568, -0.55931)]
    [InlineData("FRCFR", "FRDOL", 49.18422, -0.349)]
    [InlineData("FRCFR", "FROUI", 49.18422, -0.349)]
    [InlineData("FRDON", "FRNTE", 47.30542, -2.0983)]
    [InlineData("FRDON", "FRMTX", 47.30542, -2.0983)]
    [InlineData("FRMXN", "FRBES", 48.586, -3.83637)]
    [InlineData("FRMXN", "FRROS", 48.586, -3.83637)]
    [InlineData("FRNTE", "FRDON", 47.20921, -1.562)]
    [InlineData("FRNTE", "FRMTX", 47.20921, -1.562)]
    [InlineData("FRPOX", "FRLLG", 48.70729, -3.15537)]
    [InlineData("FRPOX", "FRLZD", 48.70729, -3.15537)]
    [InlineData("FRPSL", "FRSTP", 43.3852, 4.8121)]
    [InlineData("FRPSL", "FRFOS", 43.3852, 4.8121)]
    [InlineData("FRRCO", "FRLPE", 45.93578, -0.9547513814804098)]
    [InlineData("FRRCO", "FRLRH", 45.93578, -0.9547513814804098)]
    [InlineData("FRTON", "FRLRH", 45.94223, -0.894)]
    [InlineData("NOAKM", "NOTAE", 59.257153335723274, 5.178386114716235)]
    [InlineData("NOAKM", "NOKOP", 59.257153335723274, 5.178386114716235)]
    [InlineData("NOBER", "NOTJL", 65.365277778, 12.196666667)]
    [InlineData("NOBER", "NOBNN", 65.365277778, 12.196666667)]
    [InlineData("NODRM", "NOHOL", 59.733333, 10.25)]
    [InlineData("NODRM", "NOSVV", 59.733333, 10.25)]
    [InlineData("NOFFD", "NOFAN", 58.264166667, 6.655277778)]
    [InlineData("NOFFD", "NOKIR", 58.264166667, 6.655277778)]
    [InlineData("NOHAL", "NOFRK", 59.116667, 11.383333)]
    [InlineData("NOPOR", "NOLAR", 59.147222222, 9.653888889)]
    [InlineData("NOPOR", "NOBVK", 59.147222222, 9.653888889)]
    [InlineData("NORVK", "NOSBU", 64.864722222, 11.251944444)]
    [InlineData("NORVK", "NOOSY", 64.864722222, 11.251944444)]
    [InlineData("NOSBU", "NORVK", 64.797777778, 11.860277778)]
    [InlineData("NOSBU", "NOOSY", 64.797777778, 11.860277778)]
    [InlineData("NOSKE", "NOSPG", 59.1989, 9.61665)]
    [InlineData("NOSKE", "NOBVK", 59.1989, 9.61665)]
    [InlineData("NOSPG", "NOSKE", 59.27040159222198, 11.095117095017876)]
    [InlineData("NOSPG", "NOFRK", 59.27040159222198, 11.095117095017876)]
    [InlineData("NOTVE", "NOARE", 58.611666667, 8.9425)]
    [InlineData("NOVDS", "NOKKN", 70.07276276254053, 29.741388889)]
    [InlineData("IDAMA", "PGVAI", -4.86628, 136.79498)]
    [InlineData("IDAMA", "IDFKQ", -4.86628, 136.79498)]
    [InlineData("IDBTH", "IDNPL", -2.6356, 116.281)]
    [InlineData("IDBTH", "IDSTN", -2.6356, 116.281)]
    [InlineData("IDCXP", "CXFFC", -7.73084, 109.02591)]
    [InlineData("IDCXP", "IDTEG", -7.73084, 109.02591)]
    [InlineData("IDKKA", "BNSER", -3.0166, 114.3971)]
    [InlineData("IDKKA", "MYMYY", -3.0166, 114.3971)]
    [InlineData("IDKUM", "IDSMQ", -2.75, 111.7261)]
    [InlineData("IDKUM", "IDBDJ", -2.75, 111.7261)]
    [InlineData("IDMKQ", "AUTIS", -8.47758, 140.3783)]
    [InlineData("IDMKW", "IDFKQ", -0.8702, 134.0759)]
    [InlineData("IDSMQ", "IDKUM", -2.53945, 112.9651)]
    [InlineData("IDSMQ", "IDBDJ", -2.53945, 112.9651)]
    [InlineData("IDTAL", "IDKBU", -1.7914594594594595, 116.2169)]
    [InlineData("IDTAL", "IDLLA", -1.7914594594594595, 116.2169)]
    [InlineData("IDTBR", "IDLAT", -0.99925, 100.3734)]
    [InlineData("IDTJQ", "IDTBL", -2.74703311, 107.62783138)]
    [InlineData("IDWGP", "IDENE", -9.637890539591899, 120.25010522162248)]
    [InlineData("IDPNK", "MYKCH", -0.01447, 109.3326)]
    [InlineData("IDPNK", "IDPGK", -0.01447, 109.3326)]
    [InlineData("DKAAL", "DKHAS", 57.05, 9.933333)]
    [InlineData("DKAAL", "DKHIR", 57.05, 9.933333)]
    [InlineData("DKCPH", "SELAA", 55.7, 12.616667)]
    [InlineData("DKCPH", "DKTUB", 55.7, 12.616667)]
    [InlineData("DKHAD", "DKAAB", 55.25055, 9.505)]
    [InlineData("DKHBO", "DKHSU", 56.6387, 9.80593)]
    [InlineData("DKHBO", "DKHAS", 56.6387, 9.80593)]
    [InlineData("DKHLS", "DKFDV", 56.033333, 12.616667)]
    [InlineData("DKHLS", "SEHEL", 56.033333, 12.616667)]
    [InlineData("DKHSB", "DKLVG", 56.497, 8.5845)]
    [InlineData("DKHSB", "DKHAN", 56.497, 8.5845)]
    [InlineData("DKMRR", "DKTHN", 56.65452, 9.98335)]
    [InlineData("DKMRR", "DKHSU", 56.65452, 9.98335)]
    [InlineData("DKNVD", "DKGFH", 55.221, 11.7524)]
    [InlineData("DKNVD", "DKFAK", 55.221, 11.7524)]
    [InlineData("DKRAN", "DKAAR", 56.46251, 10.0603)]
    [InlineData("DKRAN", "DKHSU", 56.46251, 10.0603)]
    [InlineData("DKRKG", "DKSGD", 56.08568, 8.2414)]
    [InlineData("DKRKG", "DKLVG", 56.08568, 8.2414)]
    [InlineData("DKSGD", "DKRKG", 54.9156, 9.7813)]
    [InlineData("DKSGD", "DKAUB", 54.9156, 9.7813)]
    [InlineData("DKSKA", "DKFDH", 57.718, 10.6001)]
    [InlineData("DKSTE", "DKSAX", 54.98321167303336, 12.278951978256)]
    [InlineData("DKSTE", "DKSBK", 54.98321167303336, 12.278951978256)]
    [InlineData("DKTED", "DKHAN", 56.95, 8.7)]
    [InlineData("SEBOL", "SEGUS", 62.99572360758419, 17.692953408481696)]
    [InlineData("SEBOL", "SEUTA", 62.99572360758419, 17.692953408481696)]
    [InlineData("SEDOM", "SEHUS", 63.266667, 18.733333)]
    [InlineData("SEDOM", "SENOG", 63.266667, 18.733333)]
    [InlineData("SEFJA", "SESMD", 58.600277778, 11.277222222)]
    [InlineData("SEFJA", "SEBLD", 58.600277778, 11.277222222)]
    [InlineData("SEGOT", "SESTE", 57.709722222, 11.954722222)]
    [InlineData("SEGOT", "SEMSD", 57.709722222, 11.954722222)]
    [InlineData("SEGRE", "SEBLD", 58.676944444, 11.247777778)]
    [InlineData("SEGUB", "SESOE", 59.32436, 18.37942)]
    [InlineData("SEGUB", "SESTO", 59.32436, 18.37942)]
    [InlineData("SEGVX", "SENOT", 60.68278721, 17.18126732)]
    [InlineData("SEGVX", "SEKAS", 60.68278721, 17.18126732)]
    [InlineData("SEHUS", "SEDOM", 63.32740030823407, 19.139201217732833)]
    [InlineData("SEHUS", "SENOG", 63.32740030823407, 19.139201217732833)]
    [InlineData("SEIGG", "SESOO", 61.623058, 17.132909)]
    [InlineData("SEIGG", "SEHUV", 61.623058, 17.132909)]
    [InlineData("SEKLR", "SEBEA", 56.6621, 16.3708)]
    [InlineData("SEKLR", "SEDEG", 56.6621, 16.3708)]
    [InlineData("SEKRF", "SEKMH", 62.939, 17.7792)]
    [InlineData("SEKRF", "SEGUS", 62.939, 17.7792)]
    [InlineData("SEPIT", "SEBNF", 65.2359, 21.62503)]
    [InlineData("SESOE", "SEGUB", 59.2032, 17.625)]
    [InlineData("SESOE", "SESTO", 59.2032, 17.625)]
    [InlineData("SESOO", "SEIGG", 61.30665, 17.10939)]
    [InlineData("SESOO", "SESAE", 61.30665, 17.10939)]
    [InlineData("SEVAJ", "SEVIV", 62.9765, 17.7207)]
    [InlineData("SEVAJ", "SEGUS", 62.9765, 17.7207)]
    [InlineData("SEVER", "SEOSK", 57.7264, 16.5355)]
    [InlineData("SEVER", "SEVVK", 57.7264, 16.5355)]
    [InlineData("SEVST", "SESUS", 59.5902, 16.5235)]
    [InlineData("SEVST", "SESTO", 59.5902, 16.5235)]
    [InlineData("FIHIM", "FIKJO", 64.071431, 23.631756)]
    [InlineData("FIHIM", "FIKOK", 64.071431, 23.631756)]
    [InlineData("FIHLL", "FIUKP", 63.273163153, 22.23508)]
    [InlineData("FIHLL", "FIKOK", 63.273163153, 22.23508)]
    [InlineData("FIHMN", "FILOV", 60.525746, 27.178166)]
    [InlineData("FIHMN", "FIKTK", 60.525746, 27.178166)]
    [InlineData("FIKAN", "FIPRS", 63.413008, 22.277985)]
    [InlineData("FIKAN", "FIKOK", 63.413008, 22.277985)]
    [InlineData("FIKAS", "FIVAA", 62.35369, 21.215)]
    [InlineData("FIKAS", "SEOBB", 62.35369, 21.215)]
    [InlineData("FIKRS", "FITHK", 62.2794, 21.3831)]
    [InlineData("FIKRS", "SEOBB", 62.2794, 21.3831)]
    [InlineData("FIMTY", "FIPOR", 61.59631, 21.47925)]
    [InlineData("FIMTY", "FIPAR", 61.59631, 21.47925)]
    [InlineData("FINLI", "FIUKI", 60.45594, 22.0333)]
    [InlineData("FINLI", "FIPAR", 60.45594, 22.0333)]
    [InlineData("FIPOR", "FIMTY", 61.4912, 21.8001)]
    [InlineData("FIPOR", "FIPAR", 61.4912, 21.8001)]
    [InlineData("FIRAU", "FITKU", 61.12975, 21.42438)]
    [InlineData("FIRAU", "FIPAR", 61.12975, 21.42438)]
    [InlineData("FITAI", "EEVEB", 59.976, 23.428)]
    [InlineData("FITAI", "FIJUS", 59.976, 23.428)]
    [InlineData("FITHK", "FIKRS", 61.63235, 21.383)]
    [InlineData("FITHK", "FIPAR", 61.63235, 21.383)]
    [InlineData("FITKU", "FIRAU", 60.43631, 22.2178)]
    [InlineData("FITKU", "FIPAR", 60.43631, 22.2178)]
    [InlineData("FIUKI", "FINLI", 60.79513, 21.37694)]
    [InlineData("FIUKI", "FIPAR", 60.79513, 21.37694)]
    [InlineData("FIUKP", "FIHLL", 63.5262, 22.529)]
    [InlineData("FIUKP", "FIPRS", 63.5262, 22.529)]
    [InlineData("FIVAA", "FIKAS", 63.08641, 21.55136)]
    [InlineData("FIVAA", "FIPRS", 63.08641, 21.55136)]
    [InlineData("FIVEI", "FIOUL", 65.67959, 24.64753)]
    [InlineData("FIVEI", "FIKEM", 65.67959, 24.64753)]
    [InlineData("GBBIF", "GBHYM", 54.09761, -3.21442)]
    [InlineData("GBBIF", "GBFLE", 54.09761, -3.21442)]
    [InlineData("GBBLY", "GBSUN", 55.119, -1.492)]
    [InlineData("GBBLY", "GBTYM", 55.119, -1.492)]
    [InlineData("GBBOS", "GBWIS", 52.9671873311175, -0.0106477)]
    [InlineData("GBBOS", "GBKLN", 52.9671873311175, -0.0106477)]
    [InlineData("GBBRS", "GBBPT", 51.45639, -2.62891)]
    [InlineData("GBBRS", "GBAVO", 51.45639, -2.62891)]
    [InlineData("GBBRW", "GBCDF", 51.1319609, -3.0016854)]
    [InlineData("GBBRW", "GBBAD", 51.1319609, -3.0016854)]
    [InlineData("GBCBA", "GBLBD", 56.951, -7.4871)]
    [InlineData("GBCBA", "GBLMA", 56.951, -7.4871)]
    [InlineData("GBCDF", "GBBRW", 51.4494, -3.1586)]
    [InlineData("GBCDF", "GBBAD", 51.4494, -3.1586)]
    [InlineData("GBCHE", "GBLIV", 53.3218, -3.2596)]
    [InlineData("GBCHE", "GBGIS", 53.3218, -3.2596)]
    [InlineData("GBCLR", "GBLDY", 55.1376, -6.67255)]
    [InlineData("GBCLR", "IERAT", 55.1376, -6.67255)]
    [InlineData("GBCNV", "GBHLY", 53.147919703571645, -4.275065690046039)]
    [InlineData("GBCNV", "GBLIB", 53.147919703571645, -4.275065690046039)]
    [InlineData("GBDTM", "GBTNM", 50.3492, -3.575)]
    [InlineData("GBDTM", "GBBRX", 50.3492, -3.575)]
    [InlineData("GBGLW", "GBGRK", 55.8713, -4.3443)]
    [InlineData("GBGLW", "GBOKK", 55.8713, -4.3443)]
    [InlineData("GBGOO", "GBNHO", 53.7047, -0.8581)]
    [InlineData("GBGOO", "GBBRT", 53.7047, -0.8581)]
    [InlineData("GBHDD", "GBIMM", 53.72654, -0.8676)]
    [InlineData("GBHDD", "GBGSY", 53.72654, -0.8676)]
    [InlineData("GBHUL", "GBGSY", 53.73985610124605, -0.2869462138647854)]
    [InlineData("GBLBD", "GBCBA", 57.151, -7.304)]
    [InlineData("GBLBD", "GBLMA", 57.151, -7.304)]
    [InlineData("GBLDY", "GBCLR", 55.0456452, -7.2593666)]
    [InlineData("GBLDY", "IERAT", 55.0456452, -7.2593666)]
    [InlineData("GBLEI", "GBTRN", 55.989909157, -3.184572889)]
    [InlineData("GBLEI", "GBGRN", 55.989909157, -3.184572889)]
    [InlineData("GBLSS", "GBFRB", 57.718, -3.2821)]
    [InlineData("GBLSS", "GBBUH", 57.718, -3.2821)]
    [InlineData("GBMON", "GBHPT", 56.7021, -2.4642)]
    [InlineData("GBMON", "GBDUN", 56.7021, -2.4642)]
    [InlineData("GBPER", "GBDUN", 56.38629, -3.4249)]
    [InlineData("GBREN", "GBGRN", 55.88793, -4.38821)]
    [InlineData("GBREN", "GBOKK", 55.88793, -4.38821)]
    [InlineData("GBSSS", "GBAVO", 51.7164, -2.484)]
    [InlineData("GBSWY", "GBSGP", 60.133, -1.281)]
    [InlineData("GBSWY", "GBLER", 60.133, -1.281)]
    [InlineData("GBWAT", "GBBAD", 51.1838, -3.3334)]
    [InlineData("GBWIS", "GBBOS", 52.67185, 0.1564)]
    [InlineData("GBWIS", "GBKLN", 52.67185, 0.1564)]
    [InlineData("CAPCO", "CAPWE", 42.871, -79.249)]
    [InlineData("CA345", "CAMIH", 46.733333, -84.5)]
    [InlineData("CA345", "CABCM", 46.733333, -84.5)]
    [InlineData("CAAMH", "CAWND", 42.1001683, -83.1137157)]
    [InlineData("CABCM", "CATHS", 46.283333, -83.783333)]
    [InlineData("CABLC", "CAYKT", 52.3761, -126.7981)]
    [InlineData("CABLC", "CAAAL", 52.3761, -126.7981)]
    [InlineData("CABLC", "CAPAC", 52.3761, -126.7981)]
    [InlineData("CABLC", "CAPTA", 52.3761, -126.7981)]
    [InlineData("CABLC", "CACAU", 52.3761, -126.7981)]
    [InlineData("CABLR", "BSCBT", 46.18189088859148, -82.95066597508257)]
    [InlineData("CABLR", "CAMDB", 46.18189088859148, -82.95066597508257)]
    [InlineData("CABLV", "CATTC", 44.14825565763797, -77.39945554215214)]
    [InlineData("CABLV", "CAPIC", 44.14825565763797, -77.39945554215214)]
    [InlineData("CABTT", "CAKHO", 45.768811733587704, -80.56674423739571)]
    [InlineData("CABTT", "CAPRS", 45.768811733587704, -80.56674423739571)]
    [InlineData("CACAB", "CAPLI", 45.5880819, -74.4642294)]
    [InlineData("CACBG", "CAOPE", 43.95, -78.166667)]
    [InlineData("CACBG", "CAWHI", 43.95, -78.166667)]
    [InlineData("CACHI", "CARDL", 48.433333, -71.066667)]
    [InlineData("CACHI", "CALBA", 48.433333, -71.066667)]
    [InlineData("CACHI", "CAQUE", 48.433333, -71.066667)]
    [InlineData("CACHI", "CABCO", 48.433333, -71.066667)]
    [InlineData("CACOL", "CATBY", 44.50531961824517, -80.23042371013403)]
    [InlineData("CACRR", "CAPEW", 42.8213886, -82.4737281)]
    [InlineData("CACSN", "CAOAJ", 43.5, -79.6)]
    [InlineData("CACSN", "CAPCR", 43.5, -79.6)]
    [InlineData("CADLM", "CAKVL", 41.816667, -82.666667)]
    [InlineData("CADON", "CAOKA", 45.3989981, -74.0230819)]
    [InlineData("CADON", "CAHUD", 45.3989981, -74.0230819)]
    [InlineData("CAENE", "CALMN", 42.266667, -81.9)]
    [InlineData("CAFRR", "CASVN", 49.22348, -122.8559667)]
    [InlineData("CAFRR", "CAVAN", 49.22348, -122.8559667)]
    [InlineData("CAFSS", "CAGRZ", 45.6424677, -74.8667001)]
    [InlineData("CAGAT", "CAROK", 45.4757144, -75.6483255)]
    [InlineData("CAGNE", "CAKIN", 44.3238104, -76.1642394)]
    [InlineData("CAGOR", "CADCN", 49.68331, -126.11662)]
    [InlineData("CAGOR", "CAPTA", 49.68331, -126.11662)]
    [InlineData("CAGRZ", "CAFSS", 45.63071, -74.60869)]
    [InlineData("CAHAW", "CAGRZ", 45.61797, -74.61394)]
    [InlineData("CAHAW", "CAFSS", 45.61797, -74.61394)]
    [InlineData("CAHBY", "CAMIH", 48.64922, -86.31608)]
    [InlineData("CAHBY", "BSCBT", 48.64922, -86.31608)]
    [InlineData("CAHUD", "CAOKA", 45.466667, -74.133333)]
    [InlineData("CAHUD", "CAPLI", 45.466667, -74.133333)]
    [InlineData("CAHUL", "CAMAS", 45.4354, -75.70094)]
    [InlineData("CAILL", "CAWFI", 44.197047898385215, -76.73059119107259)]
    [InlineData("CAKHO", "CABTT", 45.883333, -80.75)]
    [InlineData("CAKIN", "CAGNE", 44.221880995300204, -76.49790341210253)]
    [InlineData("CAKIN", "CAWFI", 44.221880995300204, -76.49790341210253)]
    [InlineData("CAKLY", "CAYEM", 45.97026561420955, -81.51539744998063)]
    [InlineData("CAKVL", "CALMN", 42.016667, -82.733333)]
    [InlineData("CAKVL", "CADLM", 42.016667, -82.733333)]
    [InlineData("CALIC", "CAYZE", 45.985109955284386, -81.93236314295639)]
    [InlineData("CALIC", "CAYEM", 45.985109955284386, -81.93236314295639)]
    [InlineData("CALMN", "CAENE", 42.02400867898737, -82.60057877)]
    [InlineData("CALMN", "CAKVL", 42.02400867898737, -82.60057877)]
    [InlineData("CALWP", "CABWD", 49.243, -55.052)]
    [InlineData("CAMAS", "CAHUL", 45.5259228, -75.4143739)]
    [InlineData("CAMBO", "CAFSS", 45.64690446, -74.93214486166309)]
    [InlineData("CAMBO", "CAPPV", 45.64690446, -74.93214486166309)]
    [InlineData("CAMDB", "CABLR", 45.93231600949204, -83.11142294442867)]
    [InlineData("CAMDB", "CATHS", 45.93231600949204, -83.11142294442867)]
    [InlineData("CAMFD", "CATBY", 44.61743434081758, -80.59964916525514)]
    [InlineData("CAMIB", "CAPTC", 49.146388889, -122.258611111)]
    [InlineData("CAMIB", "USBLI", 49.146388889, -122.258611111)]
    [InlineData("CAMID", "CAPTH", 44.75989731503196, -79.89781871903723)]
    [InlineData("CAMIH", "CAHBY", 47.961106599226184, -84.90020881282246)]
    [InlineData("CAMIH", "CA345", 47.961106599226184, -84.90020881282246)]
    [InlineData("CAMIH", "CATHS", 47.961106599226184, -84.90020881282246)]
    [InlineData("CAMUS", "CAWDR", 44.77646, -63.15577)]
    [InlineData("CAMUS", "CAHAL", 44.77646, -63.15577)]
    [InlineData("CANOL", "CASC4", 43.2551858, -79.0609349)]
    [InlineData("CANWE", "CASVN", 49.19694, -122.91673)]
    [InlineData("CANWE", "USBWS", 49.19694, -122.91673)]
    [InlineData("CAOAJ", "CASC4", 43.433333, -79.666667)]
    [InlineData("CAOAJ", "CACSN", 43.433333, -79.666667)]
    [InlineData("CAOCL", "CAOTT", 45.5207981, -75.3999285)]
    [InlineData("CAOKA", "CAHUD", 45.4610952, -74.0826776)]
    [InlineData("CAOKA", "CADON", 45.4610952, -74.0826776)]
    [InlineData("CAOPE", "CAOSH", 43.933333, -78.283333)]
    [InlineData("CAOPE", "CACBG", 43.933333, -78.283333)]
    [InlineData("CAOSH", "CAOPE", 43.866667, -78.816667)]
    [InlineData("CAOTT", "CAOCL", 45.42729, -75.70024)]
    [InlineData("CAOWS", "CAYVV", 44.583702649512546, -80.93397614757366)]
    [InlineData("CAPAB", "CACOX", 49.228, -124.824)]
    [InlineData("CAPAB", "CANNE", 49.228, -124.824)]
    [InlineData("CAPCR", "CACSN", 43.54922504631985, -79.58305669238916)]
    [InlineData("CAPDV", "CAPST", 42.78323647152001, -80.19983941911266)]
    [InlineData("CAPEL", "CASON", 44.44559038, -81.41135838287381)]
    [InlineData("CAPEW", "CACRR", 43.0021426, -82.4191948)]
    [InlineData("CAPEW", "CAAMH", 43.0021426, -82.4191948)]
    [InlineData("CAPIC", "CABLV", 44.01719037720432, -77.13215324639063)]
    [InlineData("CAPLI", "CACAB", 45.5262246, -74.1976239)]
    [InlineData("CAPMO", "USBWS", 49.292, -122.88)]
    [InlineData("CAPMO", "USCP4", 49.292, -122.88)]
    [InlineData("CAPPV", "CAMBO", 45.6124821, -75.0166809)]
    [InlineData("CAPPV", "CAFSS", 45.6124821, -75.0166809)]
    [InlineData("CAPRS", "CABTT", 45.333333, -80.033333)]
    [InlineData("CAPST", "CAPDV", 42.65552718, -81.21295376)]
    [InlineData("CAPST", "CAPTM", 42.65552718, -81.21295376)]
    [InlineData("CAPTC", "CAMIB", 49.22828, -122.76844)]
    [InlineData("CAPTC", "CAVAN", 49.22828, -122.76844)]
    [InlineData("CAPTH", "CAMID", 44.7708530547937, -79.9395870561116)]
    [InlineData("CAPTM", "CAPST", 42.85, -79.583333)]
    [InlineData("CAQNS", "CANOL", 43.1711647, -79.056361)]
    [InlineData("CAROK", "CAGAT", 45.5516658, -75.3016107)]
    [InlineData("CASAE", "CACAB", 45.5520851, -74.3535234)]
    [InlineData("CASAE", "CAPLI", 45.5520851, -74.3535234)]
    [InlineData("CASC4", "CANOL", 43.19689118947812, -79.28891893323912)]
    [InlineData("CASC4", "CAOAJ", 43.19689118947812, -79.28891893323912)]
    [InlineData("CASON", "CAPEL", 44.5, -81.383333)]
    [InlineData("CASON", "GBTOB", 44.5, -81.383333)]
    [InlineData("CASPD", "CABVE", 49.49915894, -56.06429102)]
    [InlineData("CASTV", "CACBK", 48.51035204220985, -58.54333782429448)]
    [InlineData("CASVN", "CANWE", 49.12285, -123.18488)]
    [InlineData("CASVN", "CAFRR", 49.12285, -123.18488)]
    [InlineData("CASZT", "CACQA", 45.2404904, -74.2478943)]
    [InlineData("CATBY", "CACOL", 44.56714975197917, -80.45013352198283)]
    [InlineData("CATBY", "CAMFD", 44.56714975197917, -80.45013352198283)]
    [InlineData("CATHD", "CAWEL", 43.111687609940866, -79.19772871458375)]
    [InlineData("CATHS", "CAMDB", 46.25, -83.566667)]
    [InlineData("CATHS", "CABCM", 46.25, -83.566667)]
    [InlineData("CATTC", "CABLV", 44.100005951661274, -77.56727491706877)]
    [InlineData("CAURS", "CAROK", 45.5893239, -75.2334043)]
    [InlineData("CAURS", "CAOCL", 45.5893239, -75.2334043)]
    [InlineData("CAWDR", "CAMUS", 45.00024, -64.14984)]
    [InlineData("CAWDR", "CAHAL", 45.00024, -64.14984)]
    [InlineData("CAWEL", "CATHD", 42.99019110994087, -79.21773873264826)]
    [InlineData("CAWFI", "CAKIN", 44.200026314594766, -76.43417803327608)]
    [InlineData("CAWFI", "CAILL", 44.200026314594766, -76.43417803327608)]
    [InlineData("CAWHI", "CACBG", 43.85, -78.933333)]
    [InlineData("CAYEM", "CALIC", 45.75, -81.8)]
    [InlineData("CAYEM", "CAKLY", 45.75, -81.8)]
    [InlineData("CAYVV", "CAOWS", 44.75, -81.133333)]
    [InlineData("CAYZE", "CALIC", 45.91750274495973, -82.46192121373184)]
    [InlineData("BSCBT", "CABLR", 45.95683832048773, -83.31546145683708)]
    [InlineData("GBTOB", "CASON", 45.266667, -81.666667)]
    [InlineData("NGBON", "NGONN", 4.4255, 7.1475)]
    [InlineData("NGBON", "NGOKR", 4.4255, 7.1475)]
    [InlineData("NGBUR", "NGWAR", 5.35388117027027, 5.5008114)]
    [InlineData("NGBUR", "NGPEN", 5.35388117027027, 5.5008114)]
    [InlineData("NGCBQ", "NGQIB", 4.9834125, 8.2814076)]
    [InlineData("NGCBQ", "NGANA", 4.9834125, 8.2814076)]
    [InlineData("NGFOR", "NGESC", 5.3593387, 5.430825)]
    [InlineData("NGKOK", "NGSPL", 5.9963904, 5.4398704)]
    [InlineData("NGKOK", "NGESC", 5.9963904, 5.4398704)]
    [InlineData("NGOKR", "NGBON", 4.7228, 7.08457)]
    [InlineData("NGOKR", "NGOKN", 4.7228, 7.08457)]
    [InlineData("NGONN", "NGBON", 4.68968, 7.15818)]
    [InlineData("NGONN", "NGOKN", 4.68968, 7.15818)]
    [InlineData("NGPHC", "NGBRA", 4.7584207, 7.0040021)]
    [InlineData("NGPHC", "NGOKN", 4.7584207, 7.0040021)]
    [InlineData("NGSPL", "NGKOK", 5.9410747, 5.6481983)]
    [InlineData("NGSPL", "NGESC", 5.9410747, 5.6481983)]
    [InlineData("NGTIN", "BJCOO", 6.4300381, 3.3381447)]
    [InlineData("NGTIN", "NGLOS", 6.4300381, 3.3381447)]
    [InlineData("NGWAR", "NGBUR", 5.5136466, 5.7366134)]
    [InlineData("NGWAR", "NGESC", 5.5136466, 5.7366134)]
    [InlineData("RUARH", "RUSEW", 64.5297222, 40.5216667)]
    [InlineData("RUARH", "RUMEZ", 64.5297222, 40.5216667)]
    [InlineData("RUAZO", "RURND", 47.1185565, 39.4236994)]
    [InlineData("RUAZO", "UAMPW", 47.1185565, 39.4236994)]
    [InlineData("RUDUD", "RUDKS", 69.4245553, 86.1402762)]
    [InlineData("RUDUD", "RUIAA", 69.4245553, 86.1402762)]
    [InlineData("RUIAA", "RUDUD", 67.4591933, 86.5758692)]
    [InlineData("RUIAA", "RUDKS", 67.4591933, 86.5758692)]
    [InlineData("RUKGD", "PLGDY", 54.70429, 20.47308)]
    [InlineData("RUKGD", "SERNH", 54.70429, 20.47308)]
    [InlineData("RUMEZ", "RUARH", 65.833333, 44.183333)]
    [InlineData("RUMEZ", "RUGRH", 65.833333, 44.183333)]
    [InlineData("RUNIA", "RUSAK", 53.13107960898737, 140.73673885)]
    [InlineData("RUNIA", "RULAZ", 53.13107960898737, 140.73673885)]
    [InlineData("RUOHO", "RUIKS", 59.35254, 143.2034501972175)]
    [InlineData("RUOHO", "RUMAG", 59.35254, 143.2034501972175)]
    [InlineData("RUPRN", "RUOKT", 49.216667, 143.133333)]
    [InlineData("RUPRN", "RULES", 49.216667, 143.133333)]
    [InlineData("RURND", "RUAZO", 47.2116335, 39.7070897)]
    [InlineData("RURND", "UAMPW", 47.2116335, 39.7070897)]
    [InlineData("RUTAG", "RUYEY", 47.19904, 38.95086)]
    [InlineData("RUTAG", "UAMPW", 47.19904, 38.95086)]
    [InlineData("RUVYG", "RUPRI", 60.71831, 28.74748)]
    [InlineData("RUVYG", "RUVYS", 60.71831, 28.74748)]
    [InlineData("US8BY", "USXNA", 40.63333, -74.2001)]
    [InlineData("US8BY", "USYON", 40.63333, -74.2001)]
    [InlineData("USACI", "USDZT", 44.718, -67.4499)]
    [InlineData("USACI", "USCAS", 44.718, -67.4499)]
    [InlineData("USBFO", "USMRH", 34.7149777, -76.6640037)]
    [InlineData("USBFO", "USBPV", 34.7149777, -76.6640037)]
    [InlineData("USBPV", "USBFO", 35.533, -76.623)]
    [InlineData("USBPV", "USMRH", 35.533, -76.623)]
    [InlineData("USBRO", "USPIS", 25.9548447, -97.3946916)]
    [InlineData("USBRO", "USCRP", 25.9548447, -97.3946916)]
    [InlineData("USBWS", "USXJY", 48.9927161, -122.7612891)]
    [InlineData("USBWS", "CAPMO", 48.9927161, -122.7612891)]
    [InlineData("USCAS", "USDZT", 44.385, -68.796)]
    [InlineData("USCAS", "USZMP", 44.385, -68.796)]
    [InlineData("USCOB", "USOTH", 43.3691218, -124.211124)]
    [InlineData("USCOB", "USNPO", 43.3691218, -124.211124)]
    [InlineData("USDLG", "USUGS", 59.036, -158.468)]
    [InlineData("USDLG", "USPTH", 59.036, -158.468)]
    [InlineData("USDZT", "USCAS", 44.3539717, -68.3245514)]
    [InlineData("USDZT", "USPSM", 44.3539717, -68.3245514)]
    [InlineData("USFPR", "USNRB", 27.468, -80.313)]
    [InlineData("USFPR", "USUST", 27.468, -80.313)]
    [InlineData("USGGE", "USXMK", 33.3568552, -79.2756198)]
    [InlineData("USGGE", "USCHS", 33.3568552, -79.2756198)]
    [InlineData("USGHR", "USNPO", 46.9663419, -123.8216441)]
    [InlineData("USGHR", "USCLM", 46.9663419, -123.8216441)]
    [InlineData("USGIJ", "USLMO", 29.2474217, -89.9851991)]
    [InlineData("USGRH", "US8BY", 41.009, -73.623)]
    [InlineData("USGRH", "USORQ", 41.009, -73.623)]
    [InlineData("USHNL", "USNAX", 21.301, -157.867)]
    [InlineData("USHNL", "USKUA", 21.301, -157.867)]
    [InlineData("USKBP", "USPSM", 43.3575111, -70.4447517)]
    [InlineData("USKBP", "USZMP", 43.3575111, -70.4447517)]
    [InlineData("USMJK", "USPSL", 35.366, -120.856)]
    [InlineData("USMJK", "USPB5", 35.366, -120.856)]
    [InlineData("USMRH", "USILM", 34.7159846, -76.7041428)]
    [InlineData("USNPO", "USTDX", 44.6281693, -124.0675968)]
    [InlineData("USNRB", "USFPR", 30.397, -81.431)]
    [InlineData("USNRB", "USUST", 30.397, -81.431)]
    [InlineData("USNRB", "USSSI", 30.397, -81.431)]
    [InlineData("USOCE", "USYKW", 38.3252488, -75.0902947)]
    [InlineData("USOCE", "USCCJ", 38.3252488, -75.0902947)]
    [InlineData("USOTH", "USCOB", 43.425247, -124.212533)]
    [InlineData("USOTH", "USNPO", 43.425247, -124.212533)]
    [InlineData("USPFN", "USGIJ", 30.144, -85.66)]
    [InlineData("USPFN", "USMOB", 30.144, -85.66)]
    [InlineData("USPIS", "USBRO", 26.0776691, -97.203998)]
    [InlineData("USPIS", "USCRP", 26.0776691, -97.203998)]
    [InlineData("USPSM", "USKBP", 43.076905, -70.7500722)]
    [InlineData("USPSM", "USZMP", 43.076905, -70.7500722)]
    [InlineData("USPTH", "USDLG", 56.88333, -158.7)]
    [InlineData("USPTH", "USUGS", 56.88333, -158.7)]
    [InlineData("USRKP", "USPIS", 28.0227735, -97.0473494)]
    [InlineData("USRKP", "USYAS", 28.0227735, -97.0473494)]
    [InlineData("USSMK", "USKOT", 63.4866694, -162.0344968)]
    [InlineData("USSSI", "USDIE", 31.1464203, -81.4996973)]
    [InlineData("USUGS", "USPTH", 57.53, -157.42)]
    [InlineData("USUGS", "USDLG", 57.53, -157.42)]
    [InlineData("USUNK", "USSMK", 63.872, -160.795)]
    [InlineData("USUNK", "USOME", 63.872, -160.795)]
    [InlineData("USUST", "USFPR", 29.895, -81.31)]
    [InlineData("USUST", "USNRB", 29.895, -81.31)]
    [InlineData("USWGC", "USGGE", 34.2052223, -77.8082636)]
    [InlineData("USWGC", "USXMK", 34.2052223, -77.8082636)]
    [InlineData("USWGC", "USMRH", 34.2052223, -77.8082636)]
    [InlineData("USXJY", "USBWS", 48.597, -122.942)]
    [InlineData("USXJY", "USXSI", 48.597, -122.942)]
    [InlineData("USXMK", "USILM", 33.916, -78.019)]
    [InlineData("USXSI", "USXJY", 47.2119163, -123.0916121)]
    [InlineData("USXSI", "USTIW", 47.2119163, -123.0916121)]
    [InlineData("USYAK", "USDLG", 59.5489855, -139.7372538)]
    [InlineData("USYAK", "USELV", 59.5489855, -139.7372538)]
    [InlineData("USYKW", "USSBY", 37.2393775, -76.5078219)]
    [InlineData("USZMP", "USQSK", 42.8134454, -70.8701638)]
    [InlineData("USAPN", "USRCY", 45.066634659981645, -83.41724607290577)]
    [InlineData("USAPN", "USMI3", 45.066634659981645, -83.41724607290577)]
    [InlineData("USASF", "USCDY", 41.90327683872918, -80.7981199142364)]
    [InlineData("USASF", "USUZF", 41.90327683872918, -80.7981199142364)]
    [InlineData("USASX", "USTHB", 46.60245446600902, -90.86699357194533)]
    [InlineData("USASX", "USBFI", 46.60245446600902, -90.86699357194533)]
    [InlineData("USBCY", "USSGM", 43.6012587, -83.8908062)]
    [InlineData("USBFI", "USASX", 46.8, -90.816667)]
    [InlineData("USBFI", "USJPP", 46.8, -90.816667)]
    [InlineData("USBUF", "USYTW", 42.88220657167278, -78.88603349329125)]
    [InlineData("USCAY", "USXTT", 41.733333, -87.516667)]
    [InlineData("USCAY", "USCHI", 41.733333, -87.516667)]
    [InlineData("USCDY", "USERI", 41.96933781404531, -80.5537027326278)]
    [InlineData("USCDY", "USASF", 41.96933781404531, -80.5537027326278)]
    [InlineData("USCHI", "USCAY", 41.883333, -87.6)]
    [InlineData("USCHI", "USECH", 41.883333, -87.6)]
    [InlineData("USCLE", "USFPT", 41.500022701467785, -81.71666176913054)]
    [InlineData("USCLE", "USLOR", 41.500022701467785, -81.71666176913054)]
    [InlineData("USCSX", "USPET", 45.31832450485749, -85.26744555868956)]
    [InlineData("USDKK", "USUZF", 42.489299350320316, -79.33427902359642)]
    [InlineData("USDKK", "USERI", 42.489299350320316, -79.33427902359642)]
    [InlineData("USECH", "USCHI", 41.668000742003244, -87.43434455543043)]
    [InlineData("USECH", "USGYY", 41.668000742003244, -87.43434455543043)]
    [InlineData("USENW", "USPWA", 42.583164116676734, -87.81306295801623)]
    [InlineData("USENW", "USGRL", 42.583164116676734, -87.81306295801623)]
    [InlineData("USERI", "USDKK", 42.15, -80.1)]
    [InlineData("USERI", "USCDY", 42.15, -80.1)]
    [InlineData("USESC", "USKAU", 45.766667, -87.05)]
    [InlineData("USESC", "USGDE", 45.766667, -87.05)]
    [InlineData("USFNF", "USMBL", 44.633333, -86.25)]
    [InlineData("USFNF", "USLDM", 44.633333, -86.25)]
    [InlineData("USFPT", "USHUB", 41.766667, -81.3)]
    [InlineData("USFPT", "USCLE", 41.766667, -81.3)]
    [InlineData("USGDE", "USESC", 45.85422636253863, -87.01447623080453)]
    [InlineData("USGDE", "USGRB", 45.85422636253863, -87.01447623080453)]
    [InlineData("USGHN", "USWEK", 43.0640122, -86.2357543)]
    [InlineData("USGHN", "USMKG", 43.0640122, -86.2357543)]
    [InlineData("USGRB", "USGDE", 44.5184987, -88.0144961)]
    [InlineData("USGRB", "USKAU", 44.5184987, -88.0144961)]
    [InlineData("USGRL", "USENW", 42.3, -87.833333)]
    [InlineData("USGRL", "USRAC", 42.3, -87.833333)]
    [InlineData("USGRM", "USHTL", 47.74896348945124, -90.33143994870065)]
    [InlineData("USGRM", "USONG", 47.74896348945124, -90.33143994870065)]
    [InlineData("USGYY", "USECH", 41.62587193724635, -87.33259182323471)]
    [InlineData("USGYY", "USMGC", 41.62587193724635, -87.33259182323471)]
    [InlineData("USHB4", "USTOL", 43.85298784629706, -82.64905303453513)]
    [InlineData("USHLM", "USSXX", 42.786, -86.137)]
    [InlineData("USHLM", "USSOH", 42.786, -86.137)]
    [InlineData("USHS3", "USKWY", 45.428831187667356, -84.98311834501018)]
    [InlineData("USHTL", "USONG", 47.1230773, -88.5711142)]
    [InlineData("USHTL", "USGRM", 47.1230773, -88.5711142)]
    [InlineData("USHUB", "USVE9", 41.399948340116474, -82.55002974175953)]
    [InlineData("USHUB", "USFPT", 41.399948340116474, -82.55002974175953)]
    [InlineData("USISQ", "USTVC", 45.94857030314103, -86.24969812523152)]
    [InlineData("USJPP", "USBFI", 46.78893928639488, -90.78482676602236)]
    [InlineData("USJPP", "USWZU", 46.78893928639488, -90.78482676602236)]
    [InlineData("USKAU", "USGRB", 44.2796817, -88.2644079)]
    [InlineData("USKAU", "USESC", 44.2796817, -88.2644079)]
    [InlineData("USKWU", "USSUE", 44.4634370173852, -87.4967263140334)]
    [InlineData("USKWU", "USQAG", 44.4634370173852, -87.4967263140334)]
    [InlineData("USKWY", "USHS3", 45.783333, -84.716667)]
    [InlineData("USLAJ", "USPSS", 46.766667, -88.466667)]
    [InlineData("USLAJ", "USRGA", 46.766667, -88.466667)]
    [InlineData("USLBA", "USTWY", 44.183333, -83.55)]
    [InlineData("USLBA", "USOSC", 44.183333, -83.55)]
    [InlineData("USLDM", "USFNF", 43.9511398, -86.4599922)]
    [InlineData("USLDM", "USMBL", 43.9511398, -86.4599922)]
    [InlineData("USLOR", "USCLE", 41.472547330470654, -82.18340848084222)]
    [InlineData("USLOR", "USVE9", 41.472547330470654, -82.18340848084222)]
    [InlineData("USMBL", "USLDM", 44.2475749, -86.3149184)]
    [InlineData("USMBL", "USFNF", 44.2475749, -86.3149184)]
    [InlineData("USMCD", "USMGS", 45.84957409028781, -84.61636098563427)]
    [InlineData("USMGC", "USGYY", 41.733333, -86.9)]
    [InlineData("USMGC", "USXTT", 41.733333, -86.9)]
    [InlineData("USMGS", "USMCD", 46.416667, -86.65)]
    [InlineData("USMI3", "USAPN", 45.416703957699255, -83.78334412614849)]
    [InlineData("USMI3", "USRCY", 45.416703957699255, -83.78334412614849)]
    [InlineData("USMKE", "USUGN", 43.03318171995797, -87.88275114619616)]
    [InlineData("USMKE", "USPWA", 43.03318171995797, -87.88275114619616)]
    [InlineData("USMKG", "USGHN", 43.2301333, -86.2652683)]
    [InlineData("USMKG", "USWEK", 43.2301333, -86.2652683)]
    [InlineData("USMNM", "USOCQ", 45.095277778, -87.589444444)]
    [InlineData("USMNM", "USMOY", 45.095277778, -87.589444444)]
    [InlineData("USMOI", "USSKY", 41.883333, -83.333333)]
    [InlineData("USMOI", "USPCN", 41.883333, -83.333333)]
    [InlineData("USMOY", "USMNM", 45.08234606621342, -87.59977089237891)]
    [InlineData("USMOY", "USOCQ", 45.08234606621342, -87.59977089237891)]
    [InlineData("USMQT", "USRGA", 46.533333, -87.383333)]
    [InlineData("USMQT", "USPSS", 46.533333, -87.383333)]
    [InlineData("USMTW", "USSBM", 44.092222222, -87.648333333)]
    [InlineData("USMTW", "USTWR", 44.092222222, -87.648333333)]
    [InlineData("USOCQ", "USMOY", 44.89514700103525, -87.82924037913655)]
    [InlineData("USOCQ", "USMNM", 44.89514700103525, -87.82924037913655)]
    [InlineData("USONG", "USGRM", 46.883333, -89.333333)]
    [InlineData("USONG", "USHTL", 46.883333, -89.333333)]
    [InlineData("USOSC", "USLBA", 44.416667, -83.316667)]
    [InlineData("USOSC", "USTWY", 44.416667, -83.316667)]
    [InlineData("USOSW", "USROC", 43.466667, -76.516667)]
    [InlineData("USOSW", "USSOD", 43.466667, -76.516667)]
    [InlineData("USPCN", "USMOI", 41.516667, -82.933333)]
    [InlineData("USPCN", "USPU2", 41.516667, -82.933333)]
    [InlineData("USPET", "USCSX", 45.3788361, -84.9616293)]
    [InlineData("USPSS", "USMQT", 46.566667, -87.383333)]
    [InlineData("USPSS", "USLAJ", 46.566667, -87.383333)]
    [InlineData("USPU2", "USPCN", 41.6496253830363, -82.8126862384246)]
    [InlineData("USPU2", "USSKY", 41.6496253830363, -82.8126862384246)]
    [InlineData("USPWA", "USMKE", 43.38316119155849, -87.86640806406652)]
    [InlineData("USPWA", "USENW", 43.38316119155849, -87.86640806406652)]
    [InlineData("USQAG", "USKWU", 44.6, -87.433333)]
    [InlineData("USQAG", "USSUE", 44.6, -87.433333)]
    [InlineData("USRAC", "USGRL", 42.730335672474254, -87.78038245959193)]
    [InlineData("USRAC", "USUGN", 42.730335672474254, -87.78038245959193)]
    [InlineData("USRCY", "USMI3", 45.45, -83.816667)]
    [InlineData("USRCY", "USAPN", 45.45, -83.816667)]
    [InlineData("USRGA", "USLAJ", 46.7821008394482, -88.48212124591595)]
    [InlineData("USRGA", "USMQT", 46.7821008394482, -88.48212124591595)]
    [InlineData("USROC", "USSOD", 43.266667, -77.6)]
    [InlineData("USROC", "USOSW", 43.266667, -77.6)]
    [InlineData("USSBM", "USTWR", 43.75, -87.7)]
    [InlineData("USSBM", "USMTW", 43.75, -87.7)]
    [InlineData("USSGM", "USBCY", 43.4352747, -83.9406353)]
    [InlineData("USSKY", "USPU2", 41.45814560724117, -82.71869183193274)]
    [InlineData("USSKY", "USMOI", 41.45814560724117, -82.71869183193274)]
    [InlineData("USSOD", "USOSW", 43.266667, -76.983333)]
    [InlineData("USSOD", "USROC", 43.266667, -76.983333)]
    [InlineData("USSOH", "USHLM", 42.39944180798738, -86.2846728399932)]
    [InlineData("USSOH", "USSXX", 42.39944180798738, -86.2846728399932)]
    [InlineData("USSUE", "USQAG", 44.83353290403268, -87.38353093356415)]
    [InlineData("USSUE", "USKWU", 44.83353290403268, -87.38353093356415)]
    [InlineData("USSXX", "USSOH", 42.11942852292234, -86.48519514498471)]
    [InlineData("USSXX", "USHLM", 42.11942852292234, -86.48519514498471)]
    [InlineData("USTHB", "USWZU", 47.016667, -91.65)]
    [InlineData("USTHB", "USASX", 47.016667, -91.65)]
    [InlineData("USTOL", "USHB4", 41.7, -83.466667)]
    [InlineData("USTVC", "USISQ", 44.766667, -85.616667)]
    [InlineData("USTWR", "USMTW", 44.14288769365604, -87.56437873131094)]
    [InlineData("USTWR", "USSBM", 44.14288769365604, -87.56437873131094)]
    [InlineData("USTWY", "USOSC", 44.266667, -83.5)]
    [InlineData("USTWY", "USLBA", 44.266667, -83.5)]
    [InlineData("USUGN", "USRAC", 42.36368387304287, -87.81515555374405)]
    [InlineData("USUGN", "USMKE", 42.36368387304287, -87.81515555374405)]
    [InlineData("USUZF", "USASF", 43.0233925, -78.8847666)]
    [InlineData("USUZF", "USDKK", 43.0233925, -78.8847666)]
    [InlineData("USVE9", "USLOR", 41.433333, -82.366667)]
    [InlineData("USVE9", "USHUB", 41.433333, -82.366667)]
    [InlineData("USWEK", "USMKG", 43.395, -86.36)]
    [InlineData("USWEK", "USGHN", 43.395, -86.36)]
    [InlineData("USWZU", "USJPP", 46.666667, -90.883333)]
    [InlineData("USWZU", "USTHB", 46.666667, -90.883333)]
    [InlineData("USXTT", "USMGC", 42.083333, -87.683333)]
    [InlineData("USXTT", "USCAY", 42.083333, -87.683333)]
    [InlineData("USYTW", "USBUF", 43.2524143, -79.0509965)]
    [InlineData("USACC", "USWIH", 46.6854379, -123.7397037)]
    [InlineData("USACC", "USACJ", 46.6854379, -123.7397037)]
    [InlineData("USACG", "USALB", 42.2197, -73.8506)]
    [InlineData("USACG", "USKGT", 42.2197, -73.8506)]
    [InlineData("USACJ", "USWIH", 46.6656408, -123.7954958)]
    [InlineData("USACJ", "USACC", 46.6656408, -123.7954958)]
    [InlineData("USALB", "USRER", 42.6337741, -73.7507069)]
    [InlineData("USALB", "USACG", 42.6337741, -73.7507069)]
    [InlineData("USAUG", "USGDN", 44.3124591, -69.7716394)]
    [InlineData("USAUG", "USBTH", 44.3124591, -69.7716394)]
    [InlineData("USAXR", "USWAS", 38.804, -77.038)]
    [InlineData("USBET", "USPTU", 60.7898446, -161.7574255)]
    [InlineData("USBET", "USKKU", 60.7898446, -161.7574255)]
    [InlineData("USBGR", "USWIE", 44.794593, -68.7704774)]
    [InlineData("USBGR", "USSYP", 44.794593, -68.7704774)]
    [InlineData("USBTH", "USGDN", 43.9125682, -69.8121942)]
    [InlineData("USBTH", "USAUG", 43.9125682, -69.8121942)]
    [InlineData("USBUH", "USUAC", 40.083333, -74.866667)]
    [InlineData("USBUH", "USILG", 40.083333, -74.866667)]
    [InlineData("USBUP", "USWIE", 44.567, -68.785)]
    [InlineData("USBUP", "USSYP", 44.567, -68.785)]
    [InlineData("USCMS", "USW9A", 45.5823626, -122.3980342)]
    [InlineData("USCMS", "USVAN", 45.5823626, -122.3980342)]
    [InlineData("USCMS", "USDLS", 45.5823626, -122.3980342)]
    [InlineData("USCUB", "USXKN", 35.9163056, -76.2543262)]
    [InlineData("USCUB", "USHD4", 35.9163056, -76.2543262)]
    [InlineData("USDIE", "USSAV", 31.3652621, -81.433326)]
    [InlineData("USDIE", "USSSI", 31.3652621, -81.433326)]
    [InlineData("USDLS", "USW9A", 45.607, -121.183)]
    [InlineData("USDLS", "USWSZ", 45.607, -121.183)]
    [InlineData("USDLS", "USCMS", 45.607, -121.183)]
    [InlineData("USEEX", "USNOC", 41.351, -72.382)]
    [InlineData("USEEX", "USNLO", 41.351, -72.382)]
    [InlineData("USESR", "USBHB", 44.539, -68.424)]
    [InlineData("USESR", "US9SO", 44.539, -68.424)]
    [InlineData("USEWN", "USKJH", 35.1021206, -77.0508427)]
    [InlineData("USFDB", "USNNS", 38.2992602, -77.4534546)]
    [InlineData("USFDB", "USVI2", 38.2992602, -77.4534546)]
    [InlineData("USGDN", "USAUG", 44.2284367, -69.7684892)]
    [InlineData("USGDN", "USBTH", 44.2284367, -69.7684892)]
    [InlineData("USGDR", "USTDX", 43.72986928925786, -124.11354880960351)]
    [InlineData("USGDR", "USFNE", 43.72986928925786, -124.11354880960351)]
    [InlineData("USHD4", "USXKN", 36.183821311, -76.46622403)]
    [InlineData("USHD4", "USCUB", 36.183821311, -76.46622403)]
    [InlineData("USIL8", "USYXG", 38.164, -121.606)]
    [InlineData("USIL8", "USRVA", 38.164, -121.606)]
    [InlineData("USILG", "USBUH", 39.7342245, -75.5495891)]
    [InlineData("USILG", "USTTN", 39.7342245, -75.5495891)]
    [InlineData("USILM", "USMRH", 34.2310964, -77.9519302)]
    [InlineData("USILM", "USXMK", 34.2310964, -77.9519302)]
    [InlineData("USINV", "USUYN", 30.4015672, -90.154038)]
    [InlineData("USKAM", "USSTH", 46.0132249, -122.8524544)]
    [InlineData("USKAM", "USRAI", 46.0132249, -122.8524544)]
    [InlineData("USKGT", "USACG", 41.9210696, -73.9710718)]
    [InlineData("USKGT", "USPOU", 41.9210696, -73.9710718)]
    [InlineData("USKJH", "USEWN", 35.5406436, -77.0561685)]
    [InlineData("USKOT", "USSMK", 63.0347427, -163.5425215)]
    [InlineData("USKOT", "USSOL", 63.0347427, -163.5425215)]
    [InlineData("USLMO", "USGPT", 29.695, -91.213)]
    [InlineData("USLMO", "USGIJ", 29.695, -91.213)]
    [InlineData("USLOG", "USRAI", 46.1045351, -122.9510663)]
    [InlineData("USLOG", "USWSZ", 46.1045351, -122.9510663)]
    [InlineData("USMEM", "USBTR", 35.0745748, -90.1308028)]
    [InlineData("USNOC", "USEEX", 41.521, -72.078)]
    [InlineData("USNOC", "USNLO", 41.521, -72.078)]
    [InlineData("USORG", "USMOB", 30.0817707, -93.730124)]
    [InlineData("USORG", "USBPT", 30.0817707, -93.730124)]
    [InlineData("USPDX", "USVAN", 45.5511851, -122.6952642)]
    [InlineData("USPDX", "USSTH", 45.5511851, -122.6952642)]
    [InlineData("USPOU", "USKGT", 41.704, -73.945)]
    [InlineData("USPOU", "USSWF", 41.704, -73.945)]
    [InlineData("USQSK", "USZMP", 43.4948841, -70.4451529)]
    [InlineData("USQSK", "USPWM", 43.4948841, -70.4451529)]
    [InlineData("USRAI", "USKAM", 46.096, -122.94)]
    [InlineData("USRAI", "USLOG", 46.096, -122.94)]
    [InlineData("USRER", "USTRY", 42.6436285, -73.7462434)]
    [InlineData("USRER", "USALB", 42.6436285, -73.7462434)]
    [InlineData("USRIC", "USVI2", 37.5122881, -77.4177077)]
    [InlineData("USRIC", "USNNS", 37.5122881, -77.4177077)]
    [InlineData("USRVA", "USIL8", 38.150127, -121.6939409)]
    [InlineData("USRVA", "USSCK", 38.150127, -121.6939409)]
    [InlineData("USSAC", "USURD", 38.5763788, -121.5095829)]
    [InlineData("USSAC", "USSCK", 38.5763788, -121.5095829)]
    [InlineData("USSBY", "USCCJ", 38.3639608, -75.6061257)]
    [InlineData("USSBY", "USYKW", 38.3639608, -75.6061257)]
    [InlineData("USSCK", "USRVA", 37.953561, -121.3198521)]
    [InlineData("USSCK", "USSAC", 37.953561, -121.3198521)]
    [InlineData("USSTH", "USPDX", 45.867489, -122.7982986)]
    [InlineData("USSTH", "USKAM", 45.867489, -122.7982986)]
    [InlineData("USSWF", "USPOU", 41.5015605, -74.0046246)]
    [InlineData("USSWF", "USYON", 41.5015605, -74.0046246)]
    [InlineData("USSYP", "USBUP", 44.5126879, -68.8098304)]
    [InlineData("USSYP", "USBGR", 44.5126879, -68.8098304)]
    [InlineData("USTDX", "USGDR", 44.61522054588297, -123.93866749209005)]
    [InlineData("USTDX", "USFNE", 44.61522054588297, -123.93866749209005)]
    [InlineData("USTDX", "USNPO", 44.61522054588297, -123.93866749209005)]
    [InlineData("USTRY", "USRER", 42.7322, -73.6931832)]
    [InlineData("USTRY", "USYON", 42.7322, -73.6931832)]
    [InlineData("USTTN", "USUAC", 40.200805, -74.7638981)]
    [InlineData("USTTN", "USILG", 40.200805, -74.7638981)]
    [InlineData("USUAC", "USTTN", 40.0974652, -74.8490118)]
    [InlineData("USUAC", "USBUH", 40.0974652, -74.8490118)]
    [InlineData("USURD", "USSAC", 38.3323563, -121.5702235)]
    [InlineData("USURD", "USYXG", 38.3323563, -121.5702235)]
    [InlineData("USUYN", "USINV", 30.240836, -89.796602)]
    [InlineData("USVAN", "USCMS", 45.6263811, -122.6871587)]
    [InlineData("USVAN", "USPDX", 45.6263811, -122.6871587)]
    [InlineData("USVI2", "USFDB", 37.5297278, -76.8007485)]
    [InlineData("USVI2", "USRIC", 37.5297278, -76.8007485)]
    [InlineData("USVI2", "USNNS", 37.5297278, -76.8007485)]
    [InlineData("USW9A", "USDLS", 45.5745389, -122.3535941)]
    [InlineData("USW9A", "USCMS", 45.5745389, -122.3535941)]
    [InlineData("USWAS", "USAXR", 38.8709503, -77.0308716)]
    [InlineData("USWIE", "USBGR", 44.6333683, -68.8445863)]
    [InlineData("USWIE", "USBUP", 44.6333683, -68.8445863)]
    [InlineData("USWIH", "USACC", 46.6828387, -123.759215)]
    [InlineData("USWIH", "USACJ", 46.6828387, -123.759215)]
    [InlineData("USWSZ", "USLOG", 46.1373844, -123.3795168)]
    [InlineData("USWSZ", "USDLS", 46.1373844, -123.3795168)]
    [InlineData("USXKN", "USCUB", 35.8679996, -76.7507317)]
    [InlineData("USXKN", "USHD4", 35.8679996, -76.7507317)]
    [InlineData("USXNA", "USZZM", 40.4807823, -74.3482955)]
    [InlineData("USXNA", "US8BY", 40.4807823, -74.3482955)]
    [InlineData("USYON", "USSWF", 40.93910073019157, -73.9054656146879)]
    [InlineData("USYON", "USTRY", 40.93910073019157, -73.9054656146879)]
    [InlineData("USYON", "US8BY", 40.93910073019157, -73.9054656146879)]
    [InlineData("USYXG", "USURD", 38.2422899, -121.5145237)]
    [InlineData("USYXG", "USIL8", 38.2422899, -121.5145237)]
    public void VerifiedHarbour_reaches_the_water_pin_both_ways(
        string code,
        string partner,
        double latitude,
        double longitude
    )
    {
        var port = RouteStop.Port(code);
        Assert.Equal(RouteStop.Port(latitude, longitude), port);
        var other = RouteStop.Port(partner);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        foreach (var (start, end) in new[] { (port, other), (other, port) })
        {
            var leg = fixture.Service.CalculateRoute([start, end], deadline.Token).Legs.Single();
            Assert.False(leg.ValidationUncertain);
            Assert.Equal(port.Position, start == port ? leg.WaterPoints[0] : leg.WaterPoints[^1]);
        }
    }

    [Xunit.Trait("Suite", "Ports")]
    [Fact]
    public void Singapore_to_Ust_Luga_keeps_a_continuous_checked_offshore_run_after_refinement()
    {
        var from = RouteStop.Port("SGSIN");
        Assert.Equal(RouteStop.Port(1.2549245, 103.7802752), from);
        var to = RouteStop.Port(59.6774934, 28.4096179);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var leg = fixture.Service.CalculateRoute([from, to], deadline.Token).Legs.Single();
        Assert.False(leg.ValidationUncertain);
        Assert.Equal(from.Position, leg.WaterPoints[0]);
        Assert.Equal(to.Position, leg.WaterPoints[^1]);
        var reverseLeg = fixture.Service.CalculateRoute([to, from], deadline.Token).Legs.Single();
        Assert.False(reverseLeg.ValidationUncertain);
        Assert.Equal(to.Position, reverseLeg.WaterPoints[0]);
        Assert.Equal(from.Position, reverseLeg.WaterPoints[^1]);
        CheckContinuousClearance(leg.WaterPoints);
        CheckContinuousClearance(reverseLeg.WaterPoints);
    }

    private static void CheckContinuousClearance(IReadOnlyList<GeoPoint> points)
    {
        var coast = MaritimeNetworkLoader.LoadDefault().Coastline!;
        var run = 0d;
        var longest = 0d;
        foreach (var (a, b) in points.Zip(points.Skip(1)))
        {
            run = coast.HasShortcutCoverage(a, b) && coast.HasReferenceClearance(a, b, 18.52)
                ? run + GeographicDistance.Kilometers(a, b) : 0;
            longest = Math.Max(longest, run);
        }
        Assert.True(longest >= 18.52, $"Only {longest} km of continuous offshore clearance.");
    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("ROCEV", "ROCND", 30, 45)]
    [InlineData("ROCEV", "UAIZM", 112, 152)]
    [InlineData("ROBAB", "BGVAR", 75, 135)]
    [InlineData("ROBRA", "ROGAL", 8, 14)]
    [InlineData("ROTCE", "UAIZM", 15, 27)]
    public void Danube_connections_use_the_local_channel_in_both_directions(
        string origin, string destination, int minimumMiles, int maximumMiles
    )
    {
        var from = RouteStop.Port(origin);
        var to = RouteStop.Port(destination);
        foreach (var (start, end) in new[] { (from, to), (to, from) })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var leg = fixture.Service.CalculateRoute([start, end], deadline.Token).Legs.Single();
            Assert.False(leg.ValidationUncertain);
            Assert.InRange(leg.DistanceNauticalMiles, minimumMiles, maximumMiles);
        }
    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("JPMIS", "JPMII", 22, 32)]
    [InlineData("JPMIS", "JPYAT", 6, 11)]
    public void Misumi_routes_stay_in_the_local_seas_in_both_directions(
        string origin, string destination, int minimumMiles, int maximumMiles
    )
    {
        var from = RouteStop.Port(origin);
        var to = RouteStop.Port(destination);
        foreach (var (start, end) in new[] { (from, to), (to, from) })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var leg = fixture.Service.CalculateRoute([start, end], deadline.Token).Legs.Single();
            Assert.False(leg.ValidationUncertain);
            Assert.InRange(leg.DistanceNauticalMiles, minimumMiles, maximumMiles);
        }
    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("CNZHI", "CNNBO", 8, 16)]
    [InlineData("CNZHI", "CNZOS", 16, 28)]
    [InlineData("CNHME", "CNNBO", 90, 132)]
    [InlineData("CNHNK", "CNNJI", 345, 401)]
    public void Chinese_ports_follow_the_local_channels_in_both_directions(
        string origin, string destination, int minimumMiles, int maximumMiles
    )
    {
        var from = RouteStop.Port(origin);
        var to = RouteStop.Port(destination);
        foreach (var (start, end) in new[] { (from, to), (to, from) })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var leg = fixture.Service.CalculateRoute([start, end], deadline.Token).Legs.Single();
            Assert.False(leg.ValidationUncertain);
            Assert.InRange(leg.DistanceNauticalMiles, minimumMiles, maximumMiles);
        }
    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("NLDOR", "NLVLA", 11, 18)]
    [InlineData("NLZAA", "NLAMS", 1, 3)]
    [InlineData("NLSCI", "NLEUR", 14, 22)]
    public void Dutch_terminals_join_the_channel_before_the_entrance_in_both_directions(
        string origin, string destination, int minimumMiles, int maximumMiles
    )
    {
        var from = RouteStop.Port(origin);
        var to = RouteStop.Port(destination);
        foreach (var (start, end) in new[] { (from, to), (to, from) })
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var leg = fixture.Service.CalculateRoute([start, end], deadline.Token).Legs.Single();
            Assert.False(leg.ValidationUncertain);
            Assert.InRange(leg.DistanceNauticalMiles, minimumMiles, maximumMiles);
        }
    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [MemberData(nameof(Directions))]
    public Task PortBuildsBothWays(string code, string direction) => CheckDirection(code, direction, false);

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [MemberData(nameof(Directions))]
    public Task IndexedPortBuildsBothWays(string code, string direction) => CheckDirection(code, direction, true);

    private static readonly Lazy<Task<MaritimeRouteService>> Indexed = new(CreateVerifiedRouterAsync);

    private static async Task<MaritimeRouteService> CreateVerifiedRouterAsync()
    {
        var configured = Environment.GetEnvironmentVariable("PASSAGE_GLOBAL_LAND_INDEX_PATH");
        var fallback = GlobalLandReference.FindDefaultPath(AppContext.BaseDirectory);
        if (string.IsNullOrWhiteSpace(configured) && !File.Exists(ShorelineCache.PublishedPath) && File.Exists(fallback))
            return await MaritimeRouteService.CreateWithPublishedIndexAsync(Path.GetFullPath(fallback));
        return await MaritimeRouteService.CreateAsync();
    }

    private async Task CheckDirection(string code, string direction, bool indexed)
    {
        var fields = Controls.Value[code];
        var port = Pin(code, fields[1], fields[2]);
        var control = Pin(fields[3], fields[4], fields[5]);
        Assert.NotEqual(code, fields[3]);
        GeoPoint[] stops = direction == "Inbound" ? [control, port] : [port, control];
        using var auditCase = OpenSeaClearanceDiagnostics.BeginCase($"{code}:{direction}");
        var stopwatch = Stopwatch.StartNew();
        var captureEnabled = Environment.GetEnvironmentVariable("PASSAGE_PORT_REGRESSION_CAPTURE") == "1";
        MaritimeRouteResult? result = null;
        try
        {
            var router = indexed ? await Indexed.Value : fixture.Service;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(50));
            if (indexed)
            {
                var requested = stops.Select(p => RouteStop.Port(p.Latitude, p.Longitude)).ToArray();
                var leg = router.CalculateRoute(requested, deadline.Token).Legs.Single();
                result = new MaritimeRouteResult(leg.WaterPoints, leg.DistanceNauticalMiles)
                    { ValidationUncertain = leg.ValidationUncertain, ValidationStatus = leg.ValidationStatus };
                Assert.Equal(requested[0], leg.Departure);
                Assert.Equal(requested[1], leg.Arrival);
            }
            else
            {
                result = await router.GetRouteAsync(stops, deadline.Token);
            }
            var route = result;
            stopwatch.Stop();
            output.WriteLine($"validationUncertain={route.ValidationUncertain} case={code}-{direction}");
            if (indexed) Assert.Equal(RouteValidationStatus.IndexedClear, route.ValidationStatus);
            Assert.False(route.ValidationUncertain, $"{code}-{direction} returned unchecked geometry.");
            Assert.True(
                route.Points.Count >= 2 && route.DistanceNauticalMiles is > 0 and < double.PositiveInfinity,
                $"{code} {direction} returned an empty or invalid route."
            );
            var water = WaterRouteGeometry.Points(route.Points);
            Assert.True(water.Count >= 2);
            if (!indexed)
            {
                Assert.Equal(stops[0].Latitude, route.Points[0].Latitude, 7);
                Assert.Equal(stops[0].Longitude, route.Points[0].Longitude, 7);
                Assert.Equal(stops[1].Latitude, route.Points[^1].Latitude, 7);
                Assert.Equal(stops[1].Longitude, route.Points[^1].Longitude, 7);
                Assert.Equal(route.Points[route.Points[0].IsPortReference ? 1 : 0], water[0]);
                Assert.Equal(route.Points[route.Points[^1].IsPortReference ? ^2 : ^1], water[^1]);
            }
            Assert.False(water[0].IsPortReference);
            Assert.False(water[^1].IsPortReference);
            if (OpenSeaClearanceConfiguration.Mode == OpenSeaClearanceConfiguration.ModeValue.Enabled)
            {
                Assert.Contains(
                    OpenSeaClearanceDiagnostics.CurrentEvents,
                    decision => decision.Decision is "accepted-changed" or "accepted-unchanged" or "fallback"
                );
            }
            var verifiedFairway = stops
                .Select(PortApproachCatalog.VerifiedFairway)
                .FirstOrDefault(approach => approach is not null);
            if (verifiedFairway is { } fairway)
            {
                // Ports sharing a river join at the downstream junction before the offshore gateway.
                var shared = PortApproachCatalog.SharedHarbourApproach(stops[0], stops[1]);
                var expected = CheckedGuide(fairway.Guide);
                Assert.True(
                    shared is not null
                        ? water.SequenceEqual(shared)
                        : ContainsSubsequence(water, expected) || ContainsSubsequence(water, expected.Reverse().ToArray()),
                    $"{code} {direction} did not preserve its source-verified fairway guide."
                );
                Assert.Contains(
                    OpenSeaClearanceDiagnostics.CurrentEvents,
                    decision => decision.Decision == "verified-fairway-exemption" && decision.Details!.Contains(fairway.Source, StringComparison.Ordinal)
                );
            }
            if (captureEnabled)
            {
                output.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            code,
                            partnerCode = fields[3],
                            direction,
                            mode = Environment.GetEnvironmentVariable("PASSAGE_OPEN_SEA_CLEARANCE_MODE") ?? "Enabled(default)",
                            strictNewSystemOnly = Environment.GetEnvironmentVariable("PASSAGE_REQUIRE_GLOBAL_ROUTE") == "1",
                            input = stops,
                            points = route.Points,
                            waterPoints = water,
                            distanceNauticalMiles = route.DistanceNauticalMiles,
                            elapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
                            decisionEvents = OpenSeaClearanceDiagnostics.CurrentEvents
                        }
                    )
                );
            }
        }
        catch (Exception exception)
        {
            stopwatch.Stop();
            if (captureEnabled)
            {
                output.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            code,
                            partnerCode = fields[3],
                            direction,
                            mode = Environment.GetEnvironmentVariable("PASSAGE_OPEN_SEA_CLEARANCE_MODE") ?? "Enabled(default)",
                            strictNewSystemOnly = Environment.GetEnvironmentVariable("PASSAGE_REQUIRE_GLOBAL_ROUTE") == "1",
                            input = stops,
                            elapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
                            errorType = exception.GetType().FullName,
                            error = exception.Message,
                            decisionEvents = OpenSeaClearanceDiagnostics.CurrentEvents
                        }
                    )
                );
            }
            throw;
        }
        finally
        {
            output.WriteLine("PORT_RESULT " + JsonSerializer.Serialize(new
            {
                schema = 1, code, direction, profile = indexed ? "indexed" : "legacy",
                returned = result is not null, uncertain = result?.ValidationUncertain, status = result?.ValidationStatus.ToString(),
                fallbackAttempted = OpenSeaClearanceDiagnostics.CurrentEvents.Any(e => e.Decision == "fallback")
            }));
        }
    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("CAPHW", "CASNI")]
    [InlineData("CASNI", "CAPHW")]
    [InlineData("USMRH", "CAWEL")]
    [InlineData("CAWEL", "USMRH")]
    [InlineData("CASSM", "NZNPL")]
    [InlineData("NZNPL", "CASSM")]
    [InlineData("USLAJ", "IDSZH")]
    [InlineData("IDSZH", "USLAJ")]
    [InlineData("GBCDF", "USCAY")]
    [InlineData("USCAY", "GBCDF")]
    [InlineData("ISLSA", "JPKNU")]
    [InlineData("JPKNU", "ISLSA")]
    public void Interregional_connections_clear_the_global_shoreline(string from, string to)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var leg = fixture.Service.CalculateRoute([RouteStop.Port(from), RouteStop.Port(to)], deadline.Token).Legs.Single();
        Assert.False(leg.ValidationUncertain);
        Assert.Equal(RouteValidationStatus.IndexedClear, leg.ValidationStatus);
        Assert.True(leg.WaterPoints.Count >= 2);
        Assert.Equal(leg.WaterPoints.Count, leg.WaterPoints.Distinct().Count());
        var reference = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
        foreach (var (a, b) in leg.WaterPoints.Zip(leg.WaterPoints.Skip(1)))
        {
            Assert.True(reference.IsClear(a, b, 0, deadline.Token), $"{from} to {to}: {a} to {b}");
        }
    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("BGVAR", "NONSN")]
    [InlineData("NONSN", "BGVAR")]
    [InlineData("CAPNT", "USCPT")]
    [InlineData("USCPT", "CAPNT")]
    [InlineData("USMIA", "ESCEU")]
    [InlineData("ESCEU", "USMIA")]
    [InlineData("VICHA", "HKHKG")]
    [InlineData("USDRG", "HRROV")]
    [InlineData("JPYWT", "IEDRO")]
    [InlineData("CUBHO", "IDMOF")]
    [InlineData("PMFSP", "THKAN")]
    [InlineData("JPBPU", "SEHAN")]
    [InlineData("TONEI", "NOSVV")]
    [InlineData("BRCMC", "CABYR")]
    [InlineData("ARSJL", "FITOR")]
    [InlineData("USBAY", "IDTAL")]
    [InlineData("USFRD", "INNSA")]
    [InlineData("GRKAK", "MEBAR")]
    [InlineData("LYRLA", "KRTGA")]
    [InlineData("SEGVX", "MRNDB")]
    [InlineData("TRNEM", "USXKN")]
    [InlineData("GBCHE", "NOSLX")]
    [InlineData("USKAE", "JPIMI")]
    [InlineData("AUPTJ", "NOMRV")]
    [InlineData("LKGAL", "DKHSL")]
    [InlineData("TNBIZ", "FIPRS")]
    [InlineData("TWMZG", "PRSJU")]
    [InlineData("USSCC", "SYBAN")]
    [InlineData("HRSIB", "JPUKB")]
    [InlineData("CABKN", "IDRAQ")]
    [InlineData("JPSHN", "SJLYR")]
    [InlineData("NLHAN", "NOOSY")]
    [InlineData("SESDL", "NZWRE")]
    [InlineData("JPTGO", "ITPPF")]
    public void Ocean_connections_clear_the_global_shoreline_within_deadline(string from, string to) =>
        CheckOceanRoute(from, to, checkDistinct: true, checkStrict: false);

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("FIPAR", "USJNP")]
    [InlineData("ISTHH", "USWDC")]
    [InlineData("CABLC", "RUVYG")]
    [InlineData("USSUL", "RUPRN")]
    [InlineData("JPMIN", "CAROD")]
    [InlineData("SEUME", "NOSAU")]
    [InlineData("ITGIA", "THKRV")]
    [InlineData("GBBRX", "USPAS")]
    [InlineData("SEHAD", "CNHUI")]
    [InlineData("TNMAD", "DMRSU")]
    [InlineData("CUGYB", "CABAM")]
    [InlineData("RUPWE", "SELIM")]
    [InlineData("IDSXK", "ISVES")]
    [InlineData("IDSUG", "FKPSY")]
    [InlineData("USRKP", "ITBCE")]
    [InlineData("IDMDC", "CNZHE")]
    [InlineData("IDLAT", "IDKIJ")]
    [InlineData("THBKK", "CUHAV")]
    [InlineData("PAAML", "AEULR")]
    [InlineData("NOORS", "IDCEB")]
    [InlineData("SELLA", "FRGFR")]
    [InlineData("GAGAX", "CLPNT")]
    [InlineData("AOGPO", "CLPMC")]
    [InlineData("USBIX", "SEVAJ")]
    [InlineData("NOFAN", "CWCRB")]
    [InlineData("CAPTC", "INAZK")]
    [InlineData("CLPCH", "NOHOK")]
    [InlineData("ESMAH", "JPTTY")]
    [InlineData("NLEUR", "INBHU")]
    [InlineData("CNQZL", "AUDAM")]
    [InlineData("FIMHQ", "IDBXT")]
    [InlineData("NOARD", "EGRAB")]
    [InlineData("USPAB", "USPEC")]
    [InlineData("DKHBO", "PRPSE")]
    [InlineData("JMSLM", "CNHUA")]
    [InlineData("FIHLL", "ESIBZ")]
    [InlineData("SEVER", "PHJPM")]
    [InlineData("MYMUA", "ITMLZ")]
    [InlineData("GQSER", "USPAU")]
    [InlineData("CLCQQ", "JPCHO")]
    [InlineData("NLRTM", "JPSKT")]
    [InlineData("NLMSV", "JPSKT")]
    [InlineData("NLEUR", "JPSKT")]
    [InlineData("JPSKT", "NLRTM")]
    [InlineData("JPSKT", "NLMSV")]
    [InlineData("JPSKT", "NLEUR")]
    public void Ocean_port_routes_also_clear_the_independent_coordinate_shoreline(string from, string to) =>
        CheckOceanRoute(from, to, checkDistinct: false, checkStrict: true);

    // The old Great Lakes graph and direct Ise Bay attachment cut across mapped
    // shores, islands or breakwaters. Adding actual water must not clear those links.
    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData(43.24865, -79.212, 43.24225, -79.212)]
    [InlineData(41.97825, -83.1295, 42.22825, -83.1295)]
    [InlineData(42.273, -83.098, 42.311, -83.07463684)]
    [InlineData(45.25725, -86.41675, 41.888, -87.59875)]
    [InlineData(47.19, -87.38202565, 47.48, -87.78251603)]
    [InlineData(34.85, 136.95, 34.941, 136.78075)]
    [InlineData(26.854, -77.55225, 27.05775, -77.09375)]
    [InlineData(64.809, 11.13125, 64.86975, 11.28)]
    [InlineData(37.914, 23.0115, 37.957875, 22.945125)]
    public void Obstructed_inland_and_harbour_shortcuts_still_intersect_land(
        double startLatitude, double startLongitude, double endLatitude, double endLongitude)
    {
        var reference = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared);
        var status = reference.Check(new GeoPoint(startLatitude, startLongitude),
            new GeoPoint(endLatitude, endLongitude), 0);
        Assert.Equal(GlobalLandReference.SegmentStatus.LandIntersection, status);
    }

    [Xunit.Trait("Suite", "Ports")]
    [Theory]
    [InlineData("RUPRN", "USSUL")]
    [InlineData("RUVYG", "CABLC")]
    [InlineData("USJNP", "FIPAR")]
    [InlineData("USWDC", "ISTHH")]
    public void Ocean_connections_clear_both_shorelines_without_repeated_points(string from, string to) =>
        CheckOceanRoute(from, to, checkDistinct: true, checkStrict: true);

    private void CheckOceanRoute(string from, string to, bool checkDistinct, bool checkStrict)
    {
        var seconds = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" ? 40 : 20;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            var token = deadline.Token;
            var leg = fixture.Service.CalculateRoute([RouteStop.Port(from), RouteStop.Port(to)], token).Legs.Single();
            token.ThrowIfCancellationRequested();
            Assert.False(leg.ValidationUncertain);
            Assert.Equal(RouteValidationStatus.IndexedClear, leg.ValidationStatus);
            Assert.True(leg.WaterPoints.Count >= 2);
            if (checkDistinct) Assert.Equal(leg.WaterPoints.Count, leg.WaterPoints.Distinct().Count());
            var reference = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared).ForSearch();
            foreach (var (a, b) in leg.WaterPoints.Zip(leg.WaterPoints.Skip(1)))
            {
                if (checkStrict) Assert.True(StrictGeography.Shared.CanTravel(a, b), $"{from} to {to}: {a} to {b}");
                Assert.True(reference.IsClear(a, b, 0, token), $"{from} to {to}: {a} to {b}");
            }
            deadline.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException error) when (
            deadline.IsCancellationRequested && error.CancellationToken == deadline.Token)
        {
            throw new TimeoutException($"Route test deadline expired after {seconds}s for {from}_{to}.", error);
        }
    }

    private static GeoPoint Pin(string code, string latitude, string longitude)
    {
        var reviewed = Point(latitude, longitude);
        var directory = RouteStop.Port(code).Position;
        return directory == reviewed ? directory : reviewed;
    }

    private static GeoPoint Point(string latitude, string longitude) =>
        new(double.Parse(latitude, CultureInfo.InvariantCulture), double.Parse(longitude, CultureInfo.InvariantCulture));

    private static IReadOnlyList<GeoPoint> CheckedGuide(IReadOnlyList<GeoPoint> guide)
    {
        // The saved Rouen chord clips a bank. Require the exact checked bend while retaining every guide vertex.
        GeoPoint upstream = new(49.431716120511545, 1.0289949756186794);
        GeoPoint downstream = new(49.4041502, 1.012348);
        if (guide.Count < 5 || guide[3] != upstream || guide[4] != downstream) return guide;

        var coast = MaritimeNetworkLoader.LoadDefault().Coastline!;
        if (coast.CanTravel(upstream, downstream)) return guide;
        var reference = Assert.IsType<GlobalLandReference>(GlobalLandReference.Shared);
        GeoPoint bend = new(49.407716120511544, 1.0128499179002541);
        foreach (var (from, to) in new[] { (upstream, bend), (bend, downstream) })
        {
            Assert.True(coast.CanTravel(from, to));
            Assert.True(coast.PreservesMappedRestrictions(from, to));
            Assert.True(reference.IsClear(from, to, 0, default));
        }
        return [.. guide.Take(4), bend, .. guide.Skip(4)];
    }

    private static bool ContainsSubsequence(IReadOnlyList<GeoPoint> points, IReadOnlyList<GeoPoint> guide)
    {
        for (var start = 0; start <= points.Count - guide.Count; start++)
        {
            if (guide.Select((point, offset) => points[start + offset] == point).All(equal => equal)) return true;
        }
        return false;
    }
}

