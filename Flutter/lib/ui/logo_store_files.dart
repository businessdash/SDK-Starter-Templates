import 'dart:io';
import 'dart:typed_data';

import 'package:businessdash_sdk/businessdash_sdk.dart';
import 'package:path_provider/path_provider.dart';

BdLogoStore? logoStore() => _Files();

class _Files implements BdLogoStore {
  // Support rather than cache, which the system may empty: the logo is what
  // an app shows first, connection or not.
  final Future<Directory> _folder = getApplicationSupportDirectory().then(
      (support) => Directory('${support.path}/businessdash/logos')
          .create(recursive: true));

  Future<File> _file(String name) async =>
      File('${(await _folder).path}/$name');

  @override
  Future<Uint8List?> read(String name) async {
    final file = await _file(name);
    return await file.exists() ? file.readAsBytes() : null;
  }

  @override
  Future<void> write(String name, Uint8List bytes) async {
    // In one step, so a closed app never leaves half a file.
    final next = await _file('$name.next');
    await next.writeAsBytes(bytes, flush: true);
    await next.rename((await _file(name)).path);
  }

  @override
  Future<void> delete(String name) async {
    final file = await _file(name);
    if (await file.exists()) await file.delete();
  }
}
