import { parseDiff } from './diff-view.component';

describe('parseDiff', () => {
  it('classifies unified diff lines', () => {
    const lines = parseDiff('--- a/x\n+++ b/x\n@@ -1,2 +1,2 @@\n same\n-old\n+new\n');
    expect(lines.map((l) => l.kind)).toEqual(['meta', 'meta', 'hunk', 'context', 'del', 'add']);
  });

  it('returns nothing for an empty diff', () => {
    expect(parseDiff('')).toEqual([]);
    expect(parseDiff(null)).toEqual([]);
  });
});
