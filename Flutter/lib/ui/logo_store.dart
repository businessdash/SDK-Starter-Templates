/// Where the business's logos are kept between launches: a folder in the
/// app's own files. A web build keeps none and reads them each visit.
library;

export 'logo_store_none.dart' if (dart.library.io) 'logo_store_files.dart';
