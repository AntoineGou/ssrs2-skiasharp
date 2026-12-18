# Smoke test of a built libHarfBuzzSharp on the machine that runs it (python3 smoke.py <library> <harfbuzz source dir>):
# its version, every function of exports.txt (what the HarfBuzzSharp binding calls), a shape of Latin letters and of
# a ligature, and one subset call, with a test font of HarfBuzz's own source release.
import ctypes, os, sys

lib_path, src = sys.argv[1], sys.argv[2]
expected_version = sys.argv[3] if len(sys.argv) > 3 else '15.0.0'
hb = ctypes.CDLL(os.path.abspath(lib_path))
here = os.path.dirname(os.path.abspath(__file__))

hb.hb_version_string.restype = ctypes.c_char_p
version = hb.hb_version_string().decode()
assert version == expected_version, f'version {version}, expected {expected_version}'

names = [n.strip() for n in open(os.path.join(here, 'exports.txt')) if n.strip()]
missing = [n for n in names if not hasattr(hb, n)]
assert not missing, f'{len(missing)} missing exports: {missing[:10]}'

vp, u32, i32 = ctypes.c_void_p, ctypes.c_uint, ctypes.c_int
for name, res, args in [
    ('hb_blob_create_from_file', vp, [ctypes.c_char_p]), ('hb_face_create', vp, [vp, u32]), ('hb_font_create', vp, [vp]),
    ('hb_buffer_create', vp, []), ('hb_buffer_add_utf8', None, [vp, ctypes.c_char_p, i32, u32, i32]),
    ('hb_buffer_guess_segment_properties', None, [vp]), ('hb_shape', None, [vp, vp, vp, u32]),
    ('hb_buffer_get_length', u32, [vp]), ('hb_buffer_get_glyph_infos', vp, [vp, ctypes.POINTER(u32)]),
    ('hb_feature_from_string', i32, [ctypes.c_char_p, i32, vp]), ('hb_buffer_destroy', None, [vp]),
    ('hb_subset_input_create_or_fail', vp, []), ('hb_subset_input_unicode_set', vp, [vp]), ('hb_set_add', None, [vp, u32]),
    ('hb_subset_or_fail', vp, [vp, vp]), ('hb_face_get_glyph_count', u32, [vp]), ('hb_face_destroy', None, [vp]),
    ('hb_subset_input_destroy', None, [vp])]:
    f = getattr(hb, name); f.restype = res; f.argtypes = args

class GlyphInfo(ctypes.Structure):
    _fields_ = [('codepoint', u32), ('mask', u32), ('cluster', u32), ('var1', u32), ('var2', u32)]

# (in HarfBuzz's own tests this font shapes "ffi" as one glyph, f_f_i, and as three without liga)
font_file = os.path.join(src, 'test', 'shape', 'data', 'in-house', 'fonts', '7bbd3175734d5d291e1c15271ec0cbb97b626ebf.ttf')
face = hb.hb_face_create(hb.hb_blob_create_from_file(font_file.encode()), 0)
font = hb.hb_font_create(face)

def shape(text, features=b''):
    buf = hb.hb_buffer_create()
    hb.hb_buffer_add_utf8(buf, text, -1, 0, -1)
    hb.hb_buffer_guess_segment_properties(buf)
    feats = (ctypes.c_byte * 16)()
    n = 1 if features and hb.hb_feature_from_string(features, -1, ctypes.byref(feats)) else 0
    hb.hb_shape(font, buf, ctypes.byref(feats) if n else None, n)
    count = u32()
    infos = ctypes.cast(hb.hb_buffer_get_glyph_infos(buf, ctypes.byref(count)), ctypes.POINTER(GlyphInfo))
    glyphs = [infos[i].codepoint for i in range(count.value)]
    hb.hb_buffer_destroy(buf)
    return glyphs

latin = shape(b'ffi', b'-liga')
assert len(latin) == 3 and all(latin), f'Latin letters: {latin}'
ligature = shape(b'ffi')
assert len(ligature) == 1 and ligature[0] and ligature[0] not in latin, f'ligature: {ligature}'

subset_input = hb.hb_subset_input_create_or_fail()
unicodes = hb.hb_subset_input_unicode_set(subset_input)
for c in b'fi': hb.hb_set_add(unicodes, c)
subset = hb.hb_subset_or_fail(face, subset_input)
assert subset, 'subset failed'
glyphs_kept = hb.hb_face_get_glyph_count(subset)
assert 0 < glyphs_kept < hb.hb_face_get_glyph_count(face), f'subset kept {glyphs_kept} glyphs'
hb.hb_face_destroy(subset); hb.hb_subset_input_destroy(subset_input)

print(f'libHarfBuzzSharp {version}: {len(names)} exports; Latin {latin}, ligature {ligature}; subset of 2 characters: {glyphs_kept} glyphs')
