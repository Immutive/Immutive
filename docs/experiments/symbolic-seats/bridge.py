"""Keep the checked Roslyn assembly and extracted expressions bound together."""
import json
import subprocess

from solve import Unknown


class Host:
    def __enter__(self):
        self.process = subprocess.Popen(
            ['dotnet', 'bin/Release/net10.0/Symbolic.dll'],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
        return self

    def __exit__(self, *args):
        self.process.stdin.close()
        self.process.stdout.close()
        if self.process.wait() and not args[0]:
            raise RuntimeError('C# host failed')

    def ask(self, **payload):
        print(json.dumps(payload), file=self.process.stdin, flush=True)
        result = json.loads(self.process.stdout.readline())
        if isinstance(result, dict) and 'unknown' in result:
            raise Unknown(result['unknown'])
        return result
