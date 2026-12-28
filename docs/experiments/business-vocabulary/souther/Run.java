import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.util.Map;
import orders.*;

class Run {
    static long number(String value) {
        return Integer.parseInt(value);
    }

    static String name(Verdict verdict) {
        return switch (verdict) {
            case Accepted a -> "Accepted";
            case InvalidQuantity q -> "InvalidQuantity";
            case InsufficientStock s -> "InsufficientStock";
        };
    }

    public static void main(String[] args) throws Exception {
        var input = new BufferedReader(new InputStreamReader(System.in));
        var decoder = Allocation.$Codec.decoder();
        var replace = $Behavior.Replace.of();
        for (String line; (line = input.readLine()) != null;) {
            var row = line.split(" ");
            var parsed = decoder.decode(Map.of("stock", number(row[0]),
                "others", number(row[1]), "current", number(row[2])));
            if (parsed.isErr()) {
                System.out.println("InvalidState");
                continue;
            }
            var state = parsed.getOrThrow();
            for (int i = 3; i < row.length; i++) {
                var result = replace.apply(state, number(row[i]));
                state = result.state();
                System.out.println(name(result.verdict()) + " " + state.stock() + " "
                    + state.others() + " " + state.current());
            }
        }
    }
}
