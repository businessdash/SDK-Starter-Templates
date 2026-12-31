import 'package:businessdash_forms/businessdash_forms.dart';
import 'package:businessdash_sdk/businessdash_sdk.dart';
// ignore: deprecated_member_use
import 'package:flutter/material.dart';

import '../forms/form_hooks.dart';

// The same build settings as main.dart.
const _host =
    String.fromEnvironment('BD_HOST', defaultValue: 'https://businessdash.us');
const _publishableKey = String.fromEnvironment('BD_PK');

/// A form in a post, drawn natively. The source on each submission is the
/// post, so the lead says which one it came from. Before the app has its key,
/// it's a link to the form on the web.
class PostFormView extends StatelessWidget {
  const PostFormView({super.key, required this.form, required this.post});

  final PostForm form;

  /// The post's slug.
  final String post;

  @override
  Widget build(BuildContext context) {
    if (_publishableKey.isNotEmpty) {
      return BdForm(
        form: form.slug,
        publishableKey: _publishableKey,
        host: _host,
        submitOptions: BdSubmitOptions(source: 'blog:$post'),
        scrollable: false,
        pickFiles: pickFiles,
        openLink: openLink,
      );
    }
    final url = Uri.tryParse(form.url ?? '');
    if (url == null || !url.hasScheme) return const SizedBox.shrink();
    return Align(
      alignment: AlignmentDirectional.centerStart,
      child:
          TextButton(onPressed: () => openLink(url), child: Text(form.name)),
    );
  }
}
