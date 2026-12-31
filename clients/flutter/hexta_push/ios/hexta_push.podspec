Pod::Spec.new do |s|
  s.name             = 'hexta_push'
  s.version          = '0.10.2'
  s.summary          = 'Push campaign client: time zone, dark mode and cache folder for the Dart side.'
  s.description      = 'The native part of the hexta_push Flutter package.'
  s.homepage         = 'https://hextasoft.com'
  s.license          = { :type => 'MIT' }
  s.author           = { 'HextaSoft Digital Solutions' => 'support@hextasoft.com' }
  s.source           = { :path => '.' }
  s.source_files     = 'hexta_push/Sources/hexta_push/**/*.swift'
  s.dependency 'Flutter'
  s.platform         = :ios, '13.0'
  s.swift_version    = '5.0'
end
