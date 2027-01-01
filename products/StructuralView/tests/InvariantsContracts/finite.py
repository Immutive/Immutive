"""Check finite domains with the actual rules and generated factories from the package."""
from pathlib import Path
import re
import subprocess


QUOTE = """
public enum Payment { Card, Invoice }

[GenerateInvariantFactory]
public sealed partial class Quote
{
    public long OrderId { get; }
    public decimal UnitPrice { get; }
    [Range(1, 100)] public int Quantity { get; }
    public bool Approved { get; }
    public Payment Method { get; }

    [Invariant(nameof(OrderId))]
    private static bool Registered(long id) => id > 0;

    [Invariant(nameof(Method), nameof(Approved), nameof(UnitPrice), nameof(Quantity))]
    private static bool Credit(Payment method, bool approved, decimal price, int quantity)
    {
        if (price < 0m) return false;
        return method switch
        {
            Payment.Card => true,
            Payment.Invoice => approved || decimal.Round(price * quantity, 2) <= 500m,
            _ => false
        };
    }
}
"""
MODELS = QUOTE + """
[GenerateInvariantFactory] public sealed partial class Meter {
    public long Offset { get; }
    public decimal Step { get; }
    [Invariant(nameof(Offset))] private static bool Edge(long n) => n == long.MaxValue || n == long.MinValue;
    [Invariant(nameof(Step))] private static bool Precision(decimal step) => step.Scale == 2;
}
public enum Tier : ulong { Base = 0, Basic = 0, Premium = ulong.MaxValue }
[GenerateInvariantFactory] public sealed partial class Access {
    public Tier Level { get; }
    [Invariant(nameof(Level))] private static bool Valid(Tier level) => level == Tier.Base;
}
[GenerateInvariantFactory] public sealed partial class OptionalLimit {
    public long? Seconds { get; }
    [Invariant(nameof(Seconds))] private static bool Valid(long? seconds) => seconds is null or > 0;
}
"""


def check_finite(root: Path, tool: Path, dll: Path, executable: Path):
    def run(status, model, scope, *options):
        cmd = ["dotnet", tool, "--solve", dll, model, "--finite", *scope.split(), *options]
        result = subprocess.run(cmd, cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=60)
        text = result.stdout
        if (result.returncode != status or
                (status == 2 and "Search incomplete:" not in text) or
                (status != 0 and re.search(r"^Witness:", text, re.M)) or
                (status != 1 and re.search(r"^(Conflict:|Without |Minimum cardinality|Inclusion-minimal)", text, re.M))):
            raise ValueError((model, scope, options, status, result.returncode, text))
        return text

    def row(text, label):
        [line] = re.findall(rf"^{re.escape(label)}: (.+)$", text, re.M)
        return dict(item.split("=") for item in line.split(", "))

    def core(text, names, kind):
        [line] = re.findall(r"^Conflict: (.+)$", text, re.M)
        if (kind not in text or sorted(line.split(", ")) != sorted(names)
                or sorted(re.findall(r"^Without (.+?):", text, re.M)) != sorted(names)):
            raise ValueError(text)

    def quote(price, quantity="0..1", approved="false", method="Invoice"):
        return f"OrderId=4000000001 UnitPrice={price} Quantity={quantity} Approved={approved} Method={method}"

    for mode in ((), ("--z3", executable)):
        # 500.005 rounds to 500.00 (ToEven). The other three prices exceed the credit limit.
        text = run(0, "Quote", quote("500.005..500.008"), *mode)
        if row(text, "Witness") != dict(OrderId="4000000001", UnitPrice="500.005", Quantity="1",
                                        Approved="false", Method="Invoice"):
            raise ValueError(text)
        text = run(1, "Quote", quote("500.006..500.008"), "--minimum", *mode)
        core(text, ["Range(Quantity)", "Credit"], "Minimum cardinality")
        for name, quantity in (("Range(Quantity)", "0"), ("Credit", "1")):
            point = row(text, f"Without {name}")
            if (point.pop("UnitPrice") not in ("500.006", "500.007", "500.008") or
                    point != dict(OrderId="4000000001", Quantity=quantity, Approved="false", Method="Invoice")):
                raise ValueError(text)
        text = run(0, "Quote", quote("501", "1", "false,true", "Card,Invoice"), *mode)
        point = row(text, "Witness")
        if (point["Method"], point["Approved"]) not in {("Card", "false"), ("Card", "true"), ("Invoice", "true")}:
            raise ValueError(text)
        text = run(2, "Quote", quote("500.006"), "--minimum", "--limit", "5", *mode)
        if "Rule rows: 5" not in text or "Search limit reached" not in text:
            raise ValueError(text)
        # The three-rule conflict is larger than the pair, even though all violation codes coincide.
        text = run(1, "Budget", "Minimum=7..8 Capacity=7..8 Allocated=0..1", "--minimum", *mode)
        core(text, ["Positive", "Zero"], "Minimum cardinality")

    text = run(1, "Quote", quote("-0.01", "1", "true", "Card"))
    core(text, ["Credit"], "Inclusion-minimal")
    # An unselected branch must not multiply decimal.MaxValue by two. A reached overflow is unknown.
    maximum = "79228162514264337593543950335"
    for approved, method in (("true", "Invoice"), ("false", "Card")):
        text = run(0, "Quote", quote(maximum, "2", approved, method))
        if row(text, "Witness")["UnitPrice"] != maximum:
            raise ValueError(text)
    run(2, "Quote", quote(maximum, "2"))
    run(2, "Quote", quote("500.006"), "--minimum", "--limit", "1")

    # Equal decimal amounts can have different scales. Long endpoints must not wrap.
    for lo, hi, expected in ((-2**63, -2**63 + 1, -2**63), (2**63 - 2, 2**63 - 1, 2**63 - 1)):
        text = run(0, "Meter", f"Offset={lo}..{hi} Step=1.0,1.00")
        if row(text, "Witness") != dict(Offset=str(expected), Step="1.00"):
            raise ValueError(text)

    for alias in ("Basic", "Base"):
        if row(run(0, "Access", f"Level=Premium,{alias}"), "Witness") != {"Level": alias}:
            raise ValueError("Enum alias was changed")
    run(2, "Access", "Level=Base,Basic")
    text = run(2, "Quote", quote("1..500", "1..500"))
    if "Rule rows exceed" not in text or "Credit" not in text:
        raise ValueError(text)
    run(2, "OptionalLimit", "Seconds=1")
    for invalid in ("", "Invoice2", "1", "invoice", "Invoice,Invoice"):
        run(2, "Quote", quote("500", method=invalid))
    for invalid in ("1.0..1.01", "1e-4", "0." + "0" * 28 + "1", str(int(maximum) + 1)):
        run(2, "Quote", quote(invalid))
    run(2, "Meter", f"Offset={2**63} Step=1.00")
    run(2, "Meter", f"Offset={-2**63}..{2**63 - 1} Step=1.00")
    run(2, "Quote", quote("500", approved="1"))
    run(2, "Quote", "OrderId=4000000001 UnitPrice=500 Quantity=1 Approved=false")
    print("Verified finite order and configuration rules, decimal scale, branches and invalid domains.")
