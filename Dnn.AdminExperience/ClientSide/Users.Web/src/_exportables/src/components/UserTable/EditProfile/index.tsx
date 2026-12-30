import React, { useEffect, useLayoutEffect, useRef, useState } from "react";
import Localization from "localization";
import utilities from "utils";
import { Button } from "@dnnsoftware/dnn-react-common";
import { CommonUsersService } from "../../../services";
import "./style.less";

type Option = { value: string; label: string; code?: string };
type Region = Option & { country: string };
type Field = {
    id: number;
    name: string;
    category: string;
    categoryKey: string;
    label: string;
    help: string | null;
    value: string;
    type: "text" | "multiline" | "integer" | "boolean" | "country" | "region" | "locale" | "timezone" | "image";
    Required: boolean;
    Length: number;
    ValidationExpression: string;
};
type NativeProfile = {
    requiresLegacy: false;
    fields: Field[];
    countries: Option[];
    regions: Region[];
    locales: Option[];
    timezones: Option[];
    files: Option[];
    folder: string;
    isHostFolder: boolean;
    imageExtensions: string;
};
type LegacyProfile = { requiresLegacy: true; editProfileUrl: string };
type Profile = NativeProfile | LegacyProfile;
type ErrorResponse = { responseJSON?: { Message?: string }; responseText?: string };

function message(error: ErrorResponse | undefined): string {
    return error?.responseJSON?.Message || Localization.get("ProfileSettingsError");
}

function uploadResult(result: unknown): { FileId: string; FilePath: string } | null {
    let data: unknown = result;
    if (typeof data === "string") {
        try {
            data = JSON.parse(data);
        } catch (error) {
            if (!(error instanceof SyntaxError)) throw error;
            return null;
        }
    }
    if (typeof data !== "object" || data === null || !("FileId" in data) || !("FilePath" in data)
        || typeof data.FileId !== "string" || typeof data.FilePath !== "string") return null;
    return { FileId: data.FileId, FilePath: data.FilePath };
}

export default function EditProfile({ userId, collapse }: { userId: number; collapse: () => void }) {
    const [profile, setProfile] = useState<Profile | null>(null);
    const [values, setValues] = useState<Record<number, string>>({});
    const [error, setError] = useState("");
    const [invalid, setInvalid] = useState<Record<number, boolean>>({});
    const [saving, setSaving] = useState(false);
    const [uploading, setUploading] = useState(false);
    const generation = useRef(0);
    const formRef = useRef<HTMLFormElement>(null);

    useEffect(() => {
        const request = ++generation.current;
        setProfile(null);
        setValues({});
        setError("");
        setInvalid({});
        setSaving(false);
        setUploading(false);
        CommonUsersService.getUserProfile(userId, (data: Profile) => {
            if (generation.current !== request) return;
            setProfile(data);
            if (!data.requiresLegacy) {
                setValues(Object.fromEntries(data.fields.map(field => [field.id, field.value])));
            }
        }, (failure: ErrorResponse | undefined) => {
            if (generation.current === request) setError(message(failure));
        });
        return () => { generation.current++; };
    }, [userId]);

    useLayoutEffect(() => {
        if (!formRef.current || saving || uploading) return;
        const controls = formRef.current.querySelectorAll<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>("[data-profile-field-id]");
        const next: Record<number, boolean> = {};
        controls.forEach(control => {
            next[Number(control.dataset.profileFieldId)] = !control.validity.valid;
        });
        setInvalid(next);
    }, [profile, values, saving, uploading]);

    const change = (field: Field, value: string, valid: boolean) => {
        setInvalid(previous => ({ ...previous, [field.id]: !valid }));
        setValues(previous => {
            const next = { ...previous, [field.id]: value };
            if (profile && !profile.requiresLegacy && field.type === "country" && previous[field.id] !== value) {
                profile.fields.filter(item => item.type === "region" && item.categoryKey === field.categoryKey)
                    .forEach(item => { next[item.id] = ""; });
            }
            return next;
        });
    };

    const save = (event: React.FormEvent) => {
        event.preventDefault();
        if (!profile || profile.requiresLegacy || saving || uploading) return;
        const changed: Record<number, string> = {};
        profile.fields.forEach(field => {
            if (values[field.id] !== field.value) changed[field.id] = values[field.id];
        });
        setSaving(true);
        setError("");
        const request = generation.current;
        CommonUsersService.updateUserProfile({ userId, values: changed }, () => {
            if (generation.current !== request) return;
            utilities.notify(Localization.get("ProfileSaved"), 3000);
            collapse();
        }, (failure: ErrorResponse | undefined) => {
            if (generation.current !== request) return;
            setSaving(false);
            setError(message(failure));
        });
    };

    const upload = (field: Field, file: File | undefined) => {
        if (!profile || profile.requiresLegacy || !file) return;
        setUploading(true);
        setError("");
        const request = generation.current;
        CommonUsersService.uploadProfileImage(file, profile.folder, profile.isHostFolder, profile.imageExtensions, (result: unknown) => {
            if (generation.current !== request) return;
            const uploaded = uploadResult(result);
            setUploading(false);
            if (!uploaded?.FileId || !uploaded.FilePath) {
                setError(Localization.get("ProfileImageUploadError"));
                return;
            }
            setProfile({ ...profile, files: [...profile.files, { value: uploaded.FileId, label: file.name }] });
            change(field, uploaded.FileId, true);
        }, (failure: ErrorResponse | undefined) => {
            if (generation.current !== request) return;
            setUploading(false);
            setError(message(failure));
        });
    };

    if (error && !profile) return <div className="profile-error" role="alert">{error}</div>;
    if (!profile) return <div className="profile-loading">{Localization.get("ProfileLoading")}</div>;
    if (profile.requiresLegacy) {
        return profile.editProfileUrl
            ? <iframe className="edit-profile" title={Localization.get("ManageProfile.title")} src={profile.editProfileUrl} />
            : <div className="profile-error" role="alert">{Localization.get("ProfileLegacyUnavailable")}</div>;
    }

    const renderOptions = (options: Option[], value: string) => <>
        <option value="">{Localization.get("ProfileNotSpecified")}</option>
        {value && !options.some(option => option.value === value) && <option value={value}>{value}</option>}
        {options.map(option => <option key={option.value} value={option.value}>{option.label}</option>)}
    </>;

    const input = (field: Field) => {
        const value = values[field.id] ?? "";
        const id = `profile-${userId}-${field.id}`;
        const common = {
            id,
            className: "dnn-ui-common-single-line-input",
            "data-profile-field-id": field.id,
            disabled: saving || uploading,
            required: field.Required,
            "aria-invalid": !!invalid[field.id],
            value,
            onBlur: (event: React.FocusEvent<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>) => {
                const isInvalid = !event.currentTarget.validity.valid;
                setInvalid(previous => ({ ...previous, [field.id]: isInvalid }));
            },
            onInvalid: () => setInvalid(previous => ({ ...previous, [field.id]: true })),
            onChange: (event: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>) =>
                change(field, event.target.value, event.currentTarget.validity.valid)
        };
        switch (field.type) {
            case "multiline":
                return <textarea {...common} maxLength={field.Length > 0 ? field.Length : undefined} />;
            case "integer":
                return <input {...common} type="number" step="1" min="-2147483648" max="2147483647" />;
            case "boolean":
                return <select {...common}>{renderOptions([
                    { value: "True", label: Localization.get("ProfileTrue") },
                    { value: "False", label: Localization.get("ProfileFalse") }
                ], value)}</select>;
            case "country": {
                const text = profile.countries.find(option => option.value === value || option.code === value)?.label || value;
                return <>
                    <input {...common} value={text} list={`${id}-options`} onChange={event => {
                        const selected = profile.countries.find(option => option.label === event.target.value);
                        change(field, selected ? selected.value : event.target.value, event.currentTarget.validity.valid);
                    }} />
                    <datalist id={`${id}-options`}>{profile.countries.map(option => <option key={option.value} value={option.label} />)}</datalist>
                </>;
            }
            case "region": {
                const country = profile.fields.find(item => item.type === "country" && item.categoryKey === field.categoryKey);
                const countryValue = country ? values[country.id] : "";
                const countryId = profile.countries.find(option => option.value === countryValue || option.label === countryValue || option.code === countryValue)?.value;
                const options = profile.regions.filter(option => option.country === countryId);
                return options.length
                    ? <select {...common}>{renderOptions(options, value)}</select>
                    : <input {...common} />;
            }
            case "locale":
                return <select {...common}>{renderOptions(profile.locales, value)}</select>;
            case "timezone":
                return <select {...common}>{renderOptions(profile.timezones, value)}</select>;
            case "image":
                return <div>
                    <select {...common}>{renderOptions(profile.files, value)}</select>
                    <input aria-label={Localization.get("ProfileUploadImage")} type="file" accept="image/*"
                        disabled={saving || uploading} onChange={event => {
                            upload(field, event.target.files?.[0]);
                            event.target.value = "";
                        }} />
                </div>;
            default:
                return <input {...common} type="text" maxLength={field.Length > 0 ? field.Length : undefined} />;
        }
    };

    const categories = Array.from(new Set(profile.fields.map(field => field.categoryKey)));
    return <form ref={formRef} className="profile-editor" onSubmit={save}>
        {error && <div className="profile-error" role="alert">{error}</div>}
        {profile.fields.some(field => field.Required) && <div className="profile-required-help">{Localization.get("ProfileRequiredFields")}</div>}
        {categories.map(category => {
            const fields = profile.fields.filter(field => field.categoryKey === category);
            return <fieldset key={category}>
                <legend>{fields[0].category}</legend>
                {fields.map(field => <div className="profile-field" key={field.id}>
                    <label htmlFor={`profile-${userId}-${field.id}`} title={field.help || undefined}>
                        {field.label}{field.Required && <span className="profile-required" aria-hidden="true"> *</span>}
                    </label>
                    {input(field)}
                </div>)}
            </fieldset>;
        })}
        <div className="profile-buttons">
            <Button type="neutral" onClick={event => { event.preventDefault(); collapse(); }}>{Localization.get("btnCancel")}</Button>
            <Button type="primary" disabled={saving || uploading}>{Localization.get("ProfileSave")}</Button>
        </div>
    </form>;
}
