export default {
  base: "./",
  publicDir: "../../widgets/ancad-web",
  build: {
    outDir: "../widgets/ancad-web",
    emptyOutDir: true,
    rollupOptions: {output: {entryFileNames: "app.js", assetFileNames: "app.[ext]"}}
  }
};
