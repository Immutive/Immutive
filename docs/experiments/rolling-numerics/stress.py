"""Extra cases for the bounded candidates only. Pipe to check, then use Oracle.py."""
import math
import random
import struct
import sys

def emit(label, width, xs):
    for i, x in enumerate(xs):
        print(label, width, i, struct.pack(">d",x).hex(), sep="\t")

randoms = random.Random(534)
m = sys.float_info.max
small = math.ulp(0.0)
emit("ticks_max",65536,(-2**31 if i < 65536 else randoms.randrange(-2**31,2**31)
                      for i in range(131073)))
emit("max_recovery",65536,[m]*65536+[-m,small,0.0,-small])
emit("ticks_edge",513,([2**31-1, -2**31, 0, 1, -1, 0, 0] * 2049))
emit("wide",511,(math.ldexp(randoms.uniform(-1,1),randoms.randint(-1074,510))
                 for _ in range(8192)))
emit("special",17,[m,-m,math.inf,math.nan,-math.inf]+[small,-small,0]*8+
     [randoms.choice((small,-small,m,-m,1.0,-1.0)) for _ in range(4096)])
