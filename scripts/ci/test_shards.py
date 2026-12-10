import copy
from pathlib import Path
import tempfile
import unittest
from shards import parse_discovery, partition, validate_collections, validate_timings, validate_isolation


class ShardTests(unittest.TestCase):
    def setUp(self):
        self.groups = [dict(name=str(i), collection=None, classes=[f'N.C{i}'], weight=10-i) for i in range(6)]
        self.cases = [f'N.C{i}.Test' for i in range(6)] + ['N.C0.Theory(x: 1)', 'N.C0.Theory(x: 2)']

    def test_theories_and_new_methods_are_preserved(self):
        shards = partition(self.groups, self.cases + ['N.C0.NewTest'])
        self.assertEqual(len(shards), 6)
        self.assertEqual(sum(len(s['expectedCases']) for s in shards), 9)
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

    def test_reviewed_collection_subsets_can_use_separate_processes(self):
        groups = copy.deepcopy(self.groups)
        groups[0]['collection'] = groups[1]['collection'] = 'Shared'
        shards = partition(groups, self.cases, reviewed_collections={'Shared'})
        self.assertNotEqual(next(s['name'] for s in shards if 'N.C0' in s['classes']),
                            next(s['name'] for s in shards if 'N.C1' in s['classes']))

    def test_timing_aware_lpt_keeps_heavy_groups_apart(self):
        groups = self.groups + [dict(name='extra', classes=['N.Extra'], weight=100)]
        cases = self.cases + ['N.Extra.Test']
        timings = {f'N.C{i}': 1 for i in range(6)} | {'N.Extra': 1000, 'N.C0': 900}
        shards = partition(groups, cases, timings=timings)
        self.assertEqual(shards[0]['classes'], ['N.Extra'])
        self.assertEqual(shards[1]['classes'], ['N.C0'])
        self.assertEqual(sum(s['estimatedSeconds'] for s in shards), 1905)

    def test_empty_shards_and_invalid_weights_fail(self):
        with self.assertRaises(ValueError):
            partition(self.groups[:2], self.cases[:2])
        for value in [0, -1, float('nan'), True]:
            groups = copy.deepcopy(self.groups)
            groups[0]['weight'] = value
            with self.assertRaises(ValueError):
                partition(groups, self.cases)

    def test_timings_reject_invalid_values_and_stale_classes(self):
        for value in [[], False, 0, '']:
            with self.assertRaises(ValueError):
                partition(self.groups, self.cases, timings=value)
        for value in [-1, float('nan'), float('inf'), True, '1']:
            with self.assertRaises(ValueError):
                validate_timings({'N.C0': value}, self.groups)
        with self.assertRaises(ValueError):
            validate_timings({'Removed.Class': 1}, self.groups)
        validate_timings({'N.C0': 0}, self.groups)

    def test_mandatory_colocation_and_review_membership(self):
        manifest = dict(groups=self.groups, coLocate=[['N.C0', 'N.C1']])
        with self.assertRaises(ValueError):
            validate_isolation(manifest, Path('.'))
        manifest['groups'] = copy.deepcopy(self.groups[1:])
        manifest['groups'][0]['classes'].append('N.C0')
        validate_isolation(manifest, Path('.'))
        manifest['partitionedCollections'] = {'Shared': {'classes': ['N.C0'], 'review': 'review'}}
        with self.assertRaises(ValueError):
            validate_isolation(manifest, Path('.'))

    def test_fixture_fingerprint_changes_require_review(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root/'fixture.cs').write_text('changed')
            with self.assertRaises(ValueError):
                validate_isolation(dict(groups=self.groups, fixtureFiles={'fixture.cs': 'old'}), root)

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
