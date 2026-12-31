import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import 'client.dart';
import 'errors.dart';

enum BdLogoKind {
  /// The square one, as an app icon is: the organization's picture.
  app,

  /// The company's full logo.
  company,

  /// The website's logo, when a site has its own.
  website,
}

/// A business's logos as the dashboard has them now.
class BdBranding {
  const BdBranding({
    this.siteName,
    this.orgName,
    this.logoUrl,
    this.faviconUrl,
    this.orgIcon,
    this.companyLogoUrl,
  });

  factory BdBranding.fromJson(Map<String, dynamic> json) => BdBranding(
        siteName: json['siteName'] as String?,
        orgName: json['orgName'] as String?,
        logoUrl: json['logoUrl'] as String?,
        faviconUrl: json['faviconUrl'] as String?,
        orgIcon: json['orgIcon'] as String?,
        companyLogoUrl: json['companyLogoUrl'] as String?,
      );

  final String? siteName;
  final String? orgName;

  /// The website's logo (Site Builder).
  final String? logoUrl;
  final String? faviconUrl;

  /// The organization's square picture (Settings → Organization).
  final String? orgIcon;

  /// The company profile's logo.
  final String? companyLogoUrl;

  /// The business's name, for screen readers.
  String? get name => orgName ?? siteName;

  /// Where a logo is, or the nearest thing to it when that one isn't set.
  /// Only https: a logo shouldn't be changeable on the way.
  Uri? urlFor(BdLogoKind kind) {
    final candidates = switch (kind) {
      BdLogoKind.app => [orgIcon, faviconUrl, companyLogoUrl, logoUrl],
      BdLogoKind.company => [companyLogoUrl, logoUrl, orgIcon],
      BdLogoKind.website => [logoUrl, companyLogoUrl, orgIcon],
    };
    for (final candidate in candidates) {
      final url = candidate == null ? null : Uri.tryParse(candidate);
      if (url != null && url.scheme == 'https' && url.host.isNotEmpty) {
        return url;
      }
    }
    return null;
  }

  Map<String, dynamic> toJson() => {
        'siteName': siteName,
        'orgName': orgName,
        'logoUrl': logoUrl,
        'faviconUrl': faviconUrl,
        'orgIcon': orgIcon,
        'companyLogoUrl': companyLogoUrl,
      };
}

extension BdBrandingRequest on BdClient {
  /// The business's name and logos.
  Future<BdBranding> branding() async => BdBranding.fromJson(
      await get('sites/${Uri.encodeComponent(siteId)}/branding'));
}

/// Where a [BdLogoCache] keeps its files. This package is plain Dart, so the
/// app brings one: a folder on a phone, anything with three methods elsewhere.
abstract interface class BdLogoStore {
  /// Null when there's no such file.
  Future<Uint8List?> read(String name);
  Future<void> write(String name, Uint8List bytes);
  Future<void> delete(String name);
}

/// Keeps a business's logos and brings them up to date with the dashboard.
///
/// What was last seen is there at once, with no connection too. A check asks
/// Business Dash which logos there are now, downloads the ones that changed,
/// and removes the ones that were taken off. A check that fails changes
/// nothing. In Flutter, `BdLogo` (businessdash_forms) is the widget on top.
class BdLogoCache {
  /// With no [store], logos last until the app closes.
  BdLogoCache({BdLogoStore? store, http.Client? httpClient})
      : _store = store,
        _http = httpClient ?? http.Client();

  final BdLogoStore? _store;
  final http.Client _http;
  final _sites = <String, _Site>{};
  final _changes = StreamController<void>.broadcast();

  /// A logo is small. Anything bigger is a mistake, and isn't kept.
  static const _maxBytes = 5 * 1024 * 1024;

  /// Fires when a kept logo has been read, or replaced by a newer one.
  Stream<void> get changes => _changes.stream;

  /// The logos as last seen. Null before [open], or when none have been.
  BdBranding? branding(String siteId) => _sites[siteId]?.branding;

  /// A logo's picture as last seen, or null.
  Uint8List? bytes(BdLogoKind kind, String siteId) {
    final site = _sites[siteId];
    return site?.pictures[site.branding?.urlFor(kind)?.toString()]?.bytes;
  }

  /// Read what's kept for a site. [refresh] does this first by itself.
  Future<void> open(String siteId) => _site(siteId).opened ??= _read(siteId);

  /// Bring the kept logos up to date. True when something changed.
  ///
  /// Checks at most once per [ifOlderThan], and calls made while one is
  /// running share it, so ten logos on a screen are one request.
  Future<bool> refresh(BdClient client,
      {Duration ifOlderThan = const Duration(minutes: 5)}) async {
    if (client.siteId.isEmpty) return false;
    await open(client.siteId);
    final site = _site(client.siteId);
    final running = site.checking;
    if (running != null) return running;
    final last = site.checkedAt;
    if (last != null && DateTime.now().difference(last).abs() < ifOlderThan) {
      return false;
    }
    final check = _check(client, site);
    site.checking = check;
    try {
      return await check;
    } finally {
      site.checking = null;
    }
  }

  _Site _site(String siteId) => _sites.putIfAbsent(siteId, _Site.new);

  // A site id is a UUID; anything else can't name another file.
  String _name(String siteId, String rest) =>
      '${siteId.replaceAll(RegExp('[^A-Za-z0-9-]'), '')}-$rest';

  Future<void> _read(String siteId) async {
    final store = _store;
    if (store == null) return;
    try {
      final raw = await store.read(_name(siteId, 'index.json'));
      if (raw == null) return;
      final index = jsonDecode(utf8.decode(raw)) as Map<String, dynamic>;
      final pictures = <String, _Picture>{};
      for (final MapEntry(key: url, :value)
          in (index['files'] as Map<String, dynamic>).entries) {
        final file = value as Map<String, dynamic>;
        final bytes = await store.read(file['name'] as String);
        if (bytes != null) {
          pictures[url] =
              _Picture(file['name'] as String, file['etag'] as String?, bytes);
        }
      }
      _site(siteId)
        ..branding =
            BdBranding.fromJson(index['branding'] as Map<String, dynamic>)
        ..checkedAt =
            DateTime.fromMillisecondsSinceEpoch(index['checkedAt'] as int)
        ..pictures = pictures;
      _changes.add(null);
    } on Object {
      // Unreadable: the next check writes it again.
    }
  }

  Future<bool> _check(BdClient client, _Site site) async {
    final BdBranding now;
    try {
      now = await client.branding();
    } on BdException {
      return false;
    }
    final before = site.pictures;
    final urls = {
      for (final kind in BdLogoKind.values)
        if (now.urlFor(kind) case final url?) url.toString()
    };
    final pictures = <String, _Picture>{};
    var changed = jsonEncode(site.branding?.toJson()) != jsonEncode(now);
    var complete = true;
    for (final url in urls) {
      final kept = before[url];
      final fetched = await _fetch(client.siteId, url, kept);
      if (fetched == null) {
        complete = false;
      } else if (!identical(fetched, kept)) {
        changed = true;
      }
      if (fetched ?? kept case final picture?) pictures[url] = picture;
    }
    // A new logo that didn't arrive: keep showing the old one, and ask again.
    if (site.branding != null && pictures.length < urls.length) return false;

    site
      ..branding = now
      ..pictures = pictures
      // Due again at once when a picture is missing.
      ..checkedAt = complete ? DateTime.now() : null;
    await _write(client.siteId, site, before);
    if (changed) _changes.add(null);
    return changed;
  }

  Future<void> _write(
      String siteId, _Site site, Map<String, _Picture> before) async {
    final store = _store;
    if (store == null) return;
    try {
      final had = {for (final picture in before.values) picture.name};
      for (final picture in site.pictures.values) {
        if (!had.remove(picture.name)) {
          await store.write(picture.name, picture.bytes);
        }
      }
      // The pictures first, so what's listed is always there.
      await store.write(
        _name(siteId, 'index.json'),
        utf8.encode(jsonEncode({
          'branding': site.branding,
          'checkedAt': site.checkedAt?.millisecondsSinceEpoch ?? 0,
          'files': {
            for (final MapEntry(key: url, value: picture)
                in site.pictures.entries)
              url: {'name': picture.name, 'etag': picture.etag},
          },
        })),
      );
      for (final name in had) {
        await store.delete(name);
      }
    } on Object {
      // No room or no storage: shown until the app closes.
    }
  }

  /// [kept] itself when the picture is the same, null when it couldn't be had.
  Future<_Picture?> _fetch(String siteId, String url, _Picture? kept) async {
    try {
      // Not `client.get`: a file's address isn't ours, so it never gets the key.
      final response = await _http.get(Uri.parse(url), headers: {
        if (kept?.etag case final etag?) 'If-None-Match': etag,
      });
      if (response.statusCode == 304) return kept;
      final type = response.headers['content-type'] ?? '';
      final bytes = response.bodyBytes;
      if (response.statusCode != 200 ||
          !type.startsWith('image/') ||
          bytes.isEmpty ||
          bytes.length > _maxBytes) {
        return null;
      }
      if (kept != null && _same(kept.bytes, bytes)) return kept;
      return _Picture(
          _name(siteId, '${DateTime.now().microsecondsSinceEpoch}.logo'),
          response.headers['etag'],
          bytes);
    } on Exception {
      return null;
    }
  }

  static bool _same(Uint8List a, Uint8List b) {
    if (a.length != b.length) return false;
    for (var i = 0; i < a.length; i++) {
      if (a[i] != b[i]) return false;
    }
    return true;
  }
}

class _Site {
  BdBranding? branding;
  DateTime? checkedAt;

  /// By address, so two logos that are the same picture are one file.
  Map<String, _Picture> pictures = const {};
  Future<void>? opened;
  Future<bool>? checking;
}

class _Picture {
  const _Picture(this.name, this.etag, this.bytes);

  final String name;
  final String? etag;
  final Uint8List bytes;
}
