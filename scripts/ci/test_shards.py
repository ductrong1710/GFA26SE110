import copy
from pathlib import Path
import tempfile
import unittest
from shards import parse_discovery, partition, validate_collections


class ShardTests(unittest.TestCase):
    def setUp(self):
        self.groups = [dict(name=str(i), collection=None, classes=[f'N.C{i}'], weight=10-i) for i in range(4)]
        self.cases = [f'N.C{i}.Test' for i in range(4)] + ['N.C0.Theory(x: 1)', 'N.C0.Theory(x: 2)']

    def test_theories_and_new_methods_are_preserved(self):
        shards = partition(self.groups, self.cases + ['N.C0.NewTest'])
        self.assertEqual(sum(len(s['expectedCases']) for s in shards), 7)
        self.assertTrue(any('N.C0.Theory' in s['methods'] and 'N.C0.NewTest' in s['methods'] for s in shards))

    def test_unmapped_stale_and_duplicate_classes_fail(self):
        for groups, cases in [(self.groups, self.cases + ['N.New.Test']),
                              (self.groups, self.cases[1:4]),
                              (self.groups + [self.groups[0]], self.cases)]:
            with self.assertRaises(ValueError):
                partition(groups, cases)

    def test_collection_must_remain_indivisible(self):
        groups = copy.deepcopy(self.groups)
        groups[0]['collection'] = groups[1]['collection'] = 'Shared'
        with self.assertRaises(ValueError):
            partition(groups, self.cases)

    def test_duplicate_theory_display_names_keep_multiplicity(self):
        output = '    FarmMonitoring.UnitTests.C.T(x: null)\n' * 2
        self.assertEqual(len(parse_discovery(output, 'Unit')), 2)
        with self.assertRaises(ValueError):
            parse_discovery('No tests', 'Unit')

    def test_changed_collection_fails_and_partial_is_supported(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root/'a.cs').write_text('namespace N; [Collection("Shared")] public sealed partial class C {}')
            (root/'b.cs').write_text('namespace N; public sealed partial class C {}')
            validate_collections([dict(classes=['N.C'], collection='Shared')], root)
            with self.assertRaises(ValueError):
                validate_collections([dict(classes=['N.C'], collection=None)], root)


if __name__ == '__main__':
    unittest.main()
