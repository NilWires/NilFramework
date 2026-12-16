"""The debug adapter reads the stderr of the model and bridge processes it starts.

A child whose stderr pipe is never read stops as soon as the pipe buffer is full, and the debug session
hangs with it. The adapter therefore reads that stream to its end and keeps the last lines for the
message of a failed start.
"""
import subprocess, sys, unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'debugger'))
import adapter

# Writes about 4 MB to stderr, far more than a pipe buffer holds, and only then one line to stdout.
FLOOD = (
    'import sys\n'
    'for i in range(40000):\n'
    '    sys.stderr.write("y" * 99 + "\\n")\n'
    'sys.stderr.write("last line\\n")\n'
    'sys.stderr.flush()\n'
    'print("ready", flush=True)\n'
)


class AdapterStderr(unittest.TestCase):
    def start(self, program):
        child = subprocess.Popen([sys.executable, '-c', program], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        self.addCleanup(child.kill)
        self.addCleanup(child.stdout.close)
        self.addCleanup(child.stderr.close)
        self.addCleanup(child.wait)
        return child

    def test_a_child_that_floods_stderr_still_reaches_its_ready_line(self):
        child = self.start(FLOOD)
        errors = adapter.drain(child.stderr)
        self.assertEqual(child.stdout.readline().strip(), b'ready')
        child.wait(timeout=20)
        text = adapter.drained(*errors)
        self.assertTrue(text.endswith('last line\n') or text.endswith('last line\r\n'), text[-40:])
        self.assertEqual(len(errors[0]), 200)

    def test_a_failed_start_reports_what_the_child_wrote(self):
        child = self.start('import sys\nsys.stderr.write("no such port\\n")\nsys.exit(3)\n')
        errors = adapter.drain(child.stderr)
        self.assertEqual(child.stdout.readline(), b'')
        self.assertIn('no such port', adapter.drained(*errors))


if __name__ == '__main__':
    unittest.main()
