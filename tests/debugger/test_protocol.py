import sys
from pathlib import Path
import unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'debugger'))
from mi import parse,items,quote
from adapter import Adapter

class ProtocolTests(unittest.TestCase):
    def test_nested_mi(self):
        token,kind,value=parse('12^done,stack=[frame={level="0",args=[{name="x",value="a,b"}]},frame={level="1"}]')
        self.assertEqual((token,kind),('12','^')); self.assertEqual(items(value['stack'])[0]['args'][0]['value'],'a,b')
    def test_c_utf8_escapes(self):
        self.assertEqual(parse(r'~"caf\303\251\n"')[2],'café\n')
        self.assertEqual(parse('~"Привет"')[2],'Привет')
        self.assertEqual(parse('1^done,value='+quote('café Привет'))[2]['value'],'café Привет')
    def test_empty_results(self):
        self.assertEqual(parse('9^done,children=[]')[2]['children'],[])
        self.assertIsNone(parse('(gdb) '))
    def test_expression_rejects_every_assignment_form(self):
        # Audit B7: compound shift assignments passed the '=' guard and let GDB write target memory.
        for x in ['sum <<= 1','sum >>= 1','sum<<=1','sum>>=right','a[0] <<= 2','x <<= y == 1','sum += 1','sum -= 1','sum *= 2','sum /= 2','sum %= 2','sum &= 1','sum |= 1','sum ^= 1','sum = 1','sum=right']:
            with self.assertRaises(RuntimeError,msg=x): Adapter.expression(x)
        for x in ['sum << 1','sum >> 1','left <= right','left >= right','left == right','left != right','(sum << 2) >= right','sum<<1==right','a <= b == c']: self.assertEqual(Adapter.expression(x),x)
    def test_expression_restrictions(self):
        for x in ['sum + 3','point.X','samples[2]','sum == 12 && right != 0','(left + right)*2']: self.assertEqual(Adapter.expression(x),x)
        for x in ['Call()','sum=3','++sum','sum--','x;quit','x\n-gdb-exit','a/*x*/','a->field','(*fn)(3)','fn[0](3)','new int','delete pointer']:
            with self.assertRaises(RuntimeError): Adapter.expression(x)
    def test_mi_quoting(self):
        self.assertEqual(quote('a"b\nc'),'"a\\"b\\nc"')

if __name__=='__main__': unittest.main()
