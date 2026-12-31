"""Measures how far the golfer's feet move while they are on the ground, from a movement trace.

With debug.txt in The Climb's data folder, the console action `climb.roamtrace` starts a trace during a job on
foot and writes trace.txt to that folder when it is called again. One line per frame: frame time, stride phase,
speed, golfer position (3), left ankle (3), right ankle (3), blend, run, stride size, left held, right held,
facing, left step height, right step height, left offset, right offset, left toes (3), right toes (3), and how
high the animation has the left ankle, left toes, right ankle and right toes over their height with the foot
flat.

For each foot it reports the ball of the foot while that is on the ground, and the ankle while the heel is down:
the number of frames, the distance moved over the ground in all of them, and the worst single frame. A planted
foot should stay within about a millimetre a frame. The ball of the foot moves a centimetre or so in each
stride as the foot comes down flat from the heel, which is not slipping. A foot being stepped while standing is
left out.

usage: foot-slip.py <trace.txt> [marks.json] [first-last]
    marks.json   [[first frame, "label"], ...] to report the parts of a take separately
    first-last   also print these frames one by one
"""
import sys, json, numpy as np
a = np.array([list(map(float, l.split())) for l in open(sys.argv[1]) if l.strip()])
marks = json.load(open(sys.argv[2])) if len(sys.argv) > 2 else [[0, 'all'], [len(a), 'end']]
first = marks[0][0]; n = len(a)
pos = a[:, 3:6]; ank = [a[:, 6:9], a[:, 9:12]]; toe = [a[:, 22:25], a[:, 25:28]]
held = [a[:, 15], a[:, 16]]; ov = [a[:, 28], a[:, 30]]; tv = [a[:, 29], a[:, 31]]; rise = [a[:, 18], a[:, 19]]
def xz(v): return np.linalg.norm(v[:, [0, 2]], axis=1)
for k, (f, label) in enumerate(marks[:-1]):
    lo, hi = max(0, f - first), min(n, marks[k + 1][0] - first)
    out = []
    for s in range(2):
        i = np.arange(lo, hi - 1)
        # the ball of the foot on the ground in this frame and the next
        calm = (rise[s][i] < .001) & (rise[s][i + 1] < .001)
        ball = i[(tv[s][i] < .03) & (tv[s][i + 1] < .03) & (ov[s][i] < .1) & (ov[s][i + 1] < .1) & calm]
        heel = i[(ov[s][i] < .015) & (ov[s][i + 1] < .015) & calm]
        db = xz(toe[s][ball + 1] - toe[s][ball]) if len(ball) else np.zeros(1)
        dh = xz(ank[s][heel + 1] - ank[s][heel]) if len(heel) else np.zeros(1)
        out.append('ball %3d fr %5.1f cm worst %4.1f@%d  ankle %3d fr %5.1f cm worst %4.1f@%d  held %d' % (
            len(ball), 100 * db.sum(), 100 * db.max(), ball[db.argmax()] if len(ball) else -1,
            len(heel), 100 * dh.sum(), 100 * dh.max(), heel[dh.argmax()] if len(heel) else -1, held[s][lo:hi].sum()))
    print('%-10s %4d-%4d\n   L %s\n   R %s' % (label, lo, hi, out[0], out[1]))
if len(sys.argv) > 3:
    lo, hi = map(int, sys.argv[3].split('-'))
    for i in range(lo, hi):
        print(i, 'ph%.2f sp%.2f' % (a[i, 1], a[i, 2]), ' '.join('%s over a%.3f t%.3f held%d dAnk%.1f dToe%.1f' % ('LR'[s], ov[s][i], tv[s][i], held[s][i],
              100 * xz((ank[s][i + 1] - ank[s][i])[None])[0], 100 * xz((toe[s][i + 1] - toe[s][i])[None])[0]) for s in range(2)))
