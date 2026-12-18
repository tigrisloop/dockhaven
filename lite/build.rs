fn main() -> std::io::Result<()> {
    println!("cargo:rerun-if-changed=app.manifest");
    winresource::WindowsResource::new()
        .set("ProductName", "Dockhaven Lite")
        .set_manifest_file("app.manifest")
        .compile()
}
