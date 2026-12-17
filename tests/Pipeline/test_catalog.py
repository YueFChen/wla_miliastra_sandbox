"""Synthetic CLI tests: no installed game or player data required."""
import json
import struct
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'tools/Data/inputs'))
from archive import fields, message, number, values

SCRIPT = ROOT / 'tools/Data/inputs/BuildCatalog.py'

class CatalogTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        root = Path(self.temp.name)
        self.base, self.prefabs, self.output = root / 'excel', root / 'prefabs', root / 'out'
        (self.base / 'ExcelBinOutput').mkdir(parents=True)
        (self.base / 'TextMap').mkdir()
        self.prefabs.mkdir()
        (self.base / 'TextMap/TextMapCHS.json').write_text(json.dumps({'1': 'Effect', '2': 'Sound', '3': 'Object'}, ensure_ascii=False), encoding='utf-8')
        tables = {
            'BeyondEffect': [{'id': 11, 'LEMCMECBMGO': 1, 'HEHBNDJCHHN': 'effect-icon', 'duration': 1.5}],
            'BeyondAudioSFX': [{'EDHEEJECKKO': 12, 'nameTextMapHash': 2, 'DMCBDLHPNDP': 2500, 'EGBIOKCNHAE': 4}],
            'BeyondAudioSFXCategory': [], 'BeyondAudioMusicLib': [], 'BeyondAudioMusicCategory': [],
            'BeyondInstructionManual': [], 'BeyondRetTextMap': [],
            'ConstValue': [{'name': 'CONST_VALUE_BEYOND_MAX_NEXT_PIN_NODE_CNT', 'value': ['5']},
                           {'name': 'CONST_VALUE_BEYOND_SIGNAL_PARAM_COUNT_LIMIT', 'value': ['6']}],
            'BeyondIcon': [{'HJFNNCNJOMD': 13, 'OADANNPHEFJ': 'dir/', 'MGFKHGIIJKE': 'icon'}],
            'BeyondOfficialEntity': [{'id': 21, 'entityType': 'Gadget', 'OGNGONIHOIP': 31, 'nameTextMapHash': 3}],
            'BeyondNpcPrefabAppearance': [],
            'BeyondGadgetList': [{'MGLANOPDGAI': 'OFFICIAL', 'CNEBMBBHEHL': 21, 'nameTextMapHash': 3, 'icon': 'object-icon'}],
        }
        for name, data in tables.items():
            (self.base / 'ExcelBinOutput' / (name + 'ExcelConfigData.json')).write_text(json.dumps(data), encoding='utf-8')
        self.body = number(1, 21) + message(2, number(1, 1402) + message(22, message(1, number(1, 31))))
        (self.prefabs / 'object.mihoyobin').write_bytes(bytes(x ^ 0xe5 for x in self.body))

    def run_cli(self):
        return subprocess.run([sys.executable, str(SCRIPT), str(self.base), str(self.prefabs), '--output', str(self.output)], capture_output=True, text=True)

    def test_three_outputs(self):
        result = self.run_cli()
        self.assertEqual(result.returncode, 0, result.stderr)
        catalog = (self.output / 'BaseCatalog.pb').read_bytes()
        effect = values(catalog, 2)[0]
        self.assertEqual(values(effect, 1), [b'Effect'])
        self.assertEqual(values(effect, 2), [11])
        self.assertEqual(values(effect, 4), [1500])
        audio = values(values(catalog, 4)[0], 1)[0]
        self.assertEqual(values(audio, 1), [12])
        self.assertEqual(values(audio, 2), [b'Sound'])
        self.assertEqual(struct.unpack('<f', values(audio, 3)[0])[0], 2.5)
        self.assertEqual(values(values(catalog, 10)[0], 2), [b'dir/icon'])
        entry = values((self.output / 'OfficialObjects.pb').read_bytes(), 1)[0]
        self.assertEqual(values(entry, 1), [self.body])
        self.assertEqual(values(entry, 2), [b'Object'])
        self.assertEqual(values(entry, 3), [b'object-icon'])
        self.assertEqual((self.output / 'EntityCatalog.tsv').read_text(encoding='utf-8'), '21\t1402\t31\tobject-icon\n')

    def test_rejects_model_mismatch(self):
        bad = number(1, 21) + message(2, number(1, 1402) + message(22, message(1, number(1, 32))))
        (self.prefabs / 'object.mihoyobin').write_bytes(bytes(x ^ 0xe5 for x in bad))
        result = self.run_cli()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('model IDs differ', result.stderr)
        self.assertFalse(self.output.exists())

if __name__ == '__main__':
    unittest.main()
