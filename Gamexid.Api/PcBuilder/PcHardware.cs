using System.Text.RegularExpressions;

namespace Gamexid.Api.PcBuilder;

public record PcGraphics(string Status, string Detail);

public static class PcHardware
{
    private static Match Find(string text, string pattern) => Regex.Match(text.ToUpperInvariant(), pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static string Model(GamingCityProduct p) => p.Name.ToUpperInvariant();
    public static string? Socket(GamingCityProduct p, bool cpu)
    {
        var text = Model(p);
        var explicitSocket = Find(text, @"\b(AM[45]|LGA[\s-]*(1151|1200|1700|1851))\b");
        if (explicitSocket.Success) return Regex.Replace(explicitSocket.Value, @"[\s-]", "");
        if (cpu) {
            var intel = Find(text, @"\bI[3579][\s-]+(\d{4,5})(K|KF|F|T|KS)?\b");
            if (intel.Success) {
                var n = int.Parse(intel.Groups[1].Value);
                if (n is 6800 or 6850 or 6900 or 6950) return null;
                return n >= 12000 && n < 15000 ? "LGA1700" : n >= 10000 && n < 12000 ? "LGA1200" : n >= 6000 && n < 10000 ? "LGA1151" : null;
            }
            if (Find(text, @"\bCORE\s+ULTRA\s+[579][\s-]+2\d{2}(K|KF|F|T)?\b").Success) return "LGA1851";
            var ryzen = Find(text, @"\bRYZEN\s+[3579]\s+(?:PRO\s+)?([1-9]\d{3})(G|GE|GT|F|X|XT|X3D)?\b");
            if (ryzen.Success) {
                var n = int.Parse(ryzen.Groups[1].Value);
                return n >= 7000 && n < 10000 ? "AM5" : n >= 1000 && n < 6000 ? "AM4" : null;
            }
        } else {
            if (Find(text, @"\b(A320|A520|B350|B450|B550|X370|X470|X570)[A-Z0-9-]*\b").Success) return "AM4";
            if (Find(text, @"\b(A620|B650|B840|B850|X670|X870)[A-Z0-9-]*\b").Success) return "AM5";
            if (Find(text, @"\b(H610|H670|B660|Z690|H770|B760|Z790)[A-Z0-9-]*\b").Success) return "LGA1700";
            if (Find(text, @"\b(H410|H470|B460|Z490|H510|H570|B560|Z590)[A-Z0-9-]*\b").Success) return "LGA1200";
            if (Find(text, @"\b(H110|B150|H170|Z170|B250|H270|Z270|H310|B360|B365|H370|Z370|Z390)[A-Z0-9-]*\b").Success) return "LGA1151";
            if (Find(text, @"\b(H810|B860|Z890)[A-Z0-9-]*\b").Success) return "LGA1851";
        }
        var description = Find(p.Description, @"\b(AM[45]|LGA[\s-]*(1151|1200|1700|1851))\b");
        return description.Success ? Regex.Replace(description.Value, @"[\s-]", "") : null;
    }

    public static PcGraphics Graphics(GamingCityProduct p)
    {
        var text = Model(p);
        var intel = Find(text, @"\b(?:I[3579][\s-]+\d{4,5}|CORE\s+ULTRA\s+[579][\s-]+2\d{2})(KF|F|K|KS|T)?\b");
        bool? integrated = null;
        if (intel.Success && Socket(p, true) != null) integrated = !intel.Groups[1].Value.Contains('F');
        var ryzen = Find(text, @"\bRYZEN\s+[3579]\s+(?:PRO\s+)?([1-9]\d{3})(G|GE|GT|F|X|XT|X3D)?\b");
        if (ryzen.Success) {
            var n = int.Parse(ryzen.Groups[1].Value);
            var suffix = ryzen.Groups[2].Value;
            integrated = suffix == "F" ? false : suffix.StartsWith('G') ? true : n >= 7000 ? true : n < 6000 ? false : null;
        }
        var details = text + " " + p.Description;
        if (Find(details, @"SIN GR[AÁ]FICOS(?: INTEGRADOS)?|DISCRETE GRAPHICS (?:CARD )?REQUIRED").Success) integrated = false;
        else if (integrated == null && Find(details, @"CON GR[AÁ]FICOS INTEGRADOS|RADEON (?:VEGA|GRAPHICS)|INTEL (?:UHD|HD) GRAPHICS").Success) integrated = true;
        return integrated == true ? new("integrated", "El procesador incluye gráficos: podés usarlo sin placa dedicada si la motherboard tiene una salida de video compatible. Para juegos, evaluá el rendimiento necesario.") :
            integrated == false ? new("required", "Este procesador no tiene gráficos integrados. Agregá una placa de video dedicada para obtener imagen.") :
            new("unknown", "La ficha no permite confirmar gráficos integrados. Verificá el modelo exacto antes de omitir la placa de video.");
    }

    public static PcCheck[] Board(GamingCityProduct cpu, GamingCityProduct mother)
    {
        var a = Socket(cpu, true); var b = Socket(mother, false);
        var checks = new List<PcCheck> {
            a == null || b == null ? new("pending", "Socket del procesador y motherboard", "Falta confirmar el socket del modelo exacto.") :
            a != b ? new("incompatible", "Socket del procesador y motherboard", $"El procesador usa {a} y la motherboard {b}.") :
            new("checked", "Socket del procesador y motherboard", $"Coincide {a}; todavía debe verificarse el soporte de CPU y BIOS del fabricante.")
        };
        if (a == "LGA1151" && b == a) {
            var n = Find(cpu.Name, @"\bI[3579][\s-]+([6-9])\d{3}");
            var newer = Find(mother.Name, @"\b(H310|B360|B365|H370|Z370|Z390)").Success;
            var older = Find(mother.Name, @"\b(H110|B150|H170|Z170|B250|H270|Z270)").Success;
            if (n.Success && (int.Parse(n.Groups[1].Value) >= 8 ? older : newer))
                checks.Add(new("incompatible", "Generación del procesador", "Aunque comparten LGA1151, esta generación de Intel y el chipset de la motherboard no son compatibles."));
        }
        if (a == "AM4" && b == a && Find(mother.Name, @"\b(?:B550|A520)[A-Z0-9-]*\b").Success) {
            var ryzen = Find(cpu.Name, @"\bRYZEN\s+[3579]\s+(?:PRO\s+)?([1-5]\d{3})(G|GE|GT|X|XT|X3D)?\b");
            if (ryzen.Success && (int.Parse(ryzen.Groups[1].Value) < 3000 || int.Parse(ryzen.Groups[1].Value) < 4000 && ryzen.Groups[2].Value.StartsWith('G')))
                checks.Add(new("incompatible", "Soporte del chipset", "Esta combinación no está soportada por la tabla de compatibilidad AM4 de AMD para B550/A520. Elegí otra motherboard; una excepción requiere verificar el modelo y BIOS con el fabricante."));
        }
        return checks.ToArray();
    }
}
